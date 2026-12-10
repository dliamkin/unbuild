using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonCity
{
    // The saved game. Credits, the bag, suspicion and every brick that has
    // been taken go into one small file while the game runs, and come back
    // when it starts. Where the player stood is not kept: a session always
    // begins at the same corner.
    public sealed partial class NeonCityGame
    {
        // 2 added the upgrades. A file of version 1 loads without any. The
        // ladder came later as one more entry in their list; a file from
        // before it loads with no ladder, so the version stayed as it was.
        private const int SaveVersion = 2;
        private const string SaveFileName = "save.json";
        private const string BrokenFileName = "save.broken.json";

        // A change is on disk at most this many seconds after it happened.
        private const float SaveDelay = 5f;
        private const float WipeHoldTime = 1.5f;

        [Serializable]
        private sealed class SaveData
        {
            public int version;
            public int city;
            public int credits;
            public int[] bag;
            public int bagWorth;
            public int[] taken;
            public float suspicion;
            public bool hunted;

            /// <summary>How often each upgrade was bought, in the order of NeonUpgrade.</summary>
            public int[] upgrades;
            public List<SavedPart> parts;
        }

        /// <summary>The holes in one building part.</summary>
        [Serializable]
        private sealed class SavedPart
        {
            public int index;
            public int bricks;

            /// <summary>One bit per brick, set where the brick is gone, as base64.</summary>
            public string holes;
        }

        private bool saveDirty;
        private float saveTimer;
        private bool saveBlocked;

        // A disk can be slow, and a save can fall in the middle of the action.
        // The file is written off the main thread, one write after the other
        // in the order they were asked for.
        private Task saveWrite = Task.CompletedTask;
        private volatile bool saveFailed;
        private bool resumeHunt;
        private float wipeHold;

        /// <summary>
        /// Set before the game starts to keep the saved game in another file
        /// than the usual one. Tests use it.
        /// </summary>
        public static string SaveFileOverride { get; set; }

        /// <summary>Where the saved game is kept.</summary>
        public static string SaveFile => string.IsNullOrEmpty(SaveFileOverride)
            ? Path.Combine(Application.persistentDataPath, SaveFileName)
            : SaveFileOverride;

        // ---- Read-only state for the HUD ---------------------------------

        /// <summary>There is something to lose by starting over.</summary>
        public bool HasProgress => bricksTaken > 0 || credits > 0 || bagCount > 0 || HasUpgrades;

        private bool HasUpgrades
        {
            get
            {
                foreach (int level in upgradeLevels)
                    if (level > 0) return true;
                return false;
            }
        }

        /// <summary>Progress is being written to disk, and the last write went through.</summary>
        public bool Saving => config.SaveProgress && !saveBlocked && !saveFailed;

        /// <summary>Saving is on, but the file cannot be written.</summary>
        public bool SaveBroken => config.SaveProgress && (saveBlocked || saveFailed);

        /// <summary>The saved game was left during a hunt. The patrol is out again once play starts.</summary>
        public bool HuntWaiting => resumeHunt;

        /// <summary>How far the hold that wipes the saved game has come, 0 to 1.</summary>
        public float WipeProgress => Mathf.Clamp01(wipeHold / WipeHoldTime);

        /// <summary>Time.time of the last wipe, or a large negative number.</summary>
        public float LastWipeTime { get; private set; } = -1000f;

        // ---- Loading -----------------------------------------------------

        private void LoadGame()
        {
            if (!config.SaveProgress) return;

            string path = SaveFile;
            SaveData data;
            try
            {
                if (!File.Exists(path)) return;
                data = JsonUtility.FromJson<SaveData>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("Neon City: the saved game could not be read and was not " +
                                 $"loaded ({exception.Message}).");
                SetAside(path);
                return;
            }

            if (data == null || data.version < 1 || data.version > SaveVersion)
            {
                Debug.LogWarning("Neon City: the saved game is not from this version of the " +
                                 "game and was not loaded.");
                SetAside(path);
                return;
            }

            credits = Mathf.Max(0, data.credits);
            EmptyBag();
            for (int i = 0; data.bag != null && i < data.bag.Length && i < bagByColor.Length; i++)
            {
                bagByColor[i] = Mathf.Max(0, data.bag[i]);
                bagCount += bagByColor[i];
            }
            bagWorth = bagCount > 0 ? Mathf.Max(0, data.bagWorth) : 0;
            suspicion = Mathf.Clamp(data.suspicion, 0f, 100f);
            resumeHunt = data.hunted;
            for (int i = 0; i < UpgradeCount; i++)
            {
                int level = data.upgrades != null && i < data.upgrades.Length ? data.upgrades[i] : 0;
                upgradeLevels[i] = Mathf.Clamp(level, 0, UpgradeMaxLevel((NeonUpgrade)i));
            }

            if (data.city != world.Fingerprint)
            {
                // Credits and the bag are still good. The holes are not: they
                // would open in the wrong walls.
                Debug.LogWarning("Neon City: the city is not the one the saved game was " +
                                 "played in. Credits and the bag were loaded, the taken " +
                                 "bricks were not.");
                return;
            }

            for (int i = 0; data.taken != null && i < data.taken.Length && i < bricksByColor.Length; i++)
                bricksByColor[i] = Mathf.Max(0, data.taken[i]);

            if (data.parts == null) return;
            foreach (SavedPart saved in data.parts)
            {
                if (saved == null || string.IsNullOrEmpty(saved.holes)) continue;
                try
                {
                    bricksTaken += world.SetHoles(saved.index, saved.bricks,
                                                  Convert.FromBase64String(saved.holes));
                }
                catch (FormatException)
                {
                    // One damaged entry costs its own holes, not the rest.
                }
            }
        }

        /// <summary>
        /// Moves a file that could not be loaded out of the way, so that the
        /// next save does not destroy it.
        /// </summary>
        private void SetAside(string path)
        {
            try
            {
                string aside = Path.Combine(Path.GetDirectoryName(path) ?? "", BrokenFileName);
                if (File.Exists(aside)) File.Delete(aside);
                File.Move(path, aside);
                Debug.LogWarning($"Neon City: it was kept as {BrokenFileName}.");
            }
            catch (Exception)
            {
                saveBlocked = true;
                Debug.LogWarning("Neon City: it could not be moved aside either. Nothing is " +
                                 "saved this session, so the file is left as it is.");
            }
        }

        // ---- Saving ------------------------------------------------------

        /// <summary>Something worth keeping has changed. It is written within a few seconds.</summary>
        private void SaveSoon()
        {
            saveDirty = true;
        }

        private void SaveIfDirty()
        {
            if (saveDirty && world != null) SaveGame();
        }

        private void SaveGame()
        {
            saveDirty = false;
            saveTimer = 0f;
            if (!config.SaveProgress || saveBlocked) return;

            // A bust is settled the moment it happens. What is written is
            // what play goes on with once the screen has cleared.
            bool busted = mode == NeonGameMode.Busted;
            var data = new SaveData
            {
                version = SaveVersion,
                city = world.Fingerprint,
                credits = credits,
                bag = (int[])bagByColor.Clone(),
                bagWorth = bagWorth,
                taken = (int[])bricksByColor.Clone(),
                suspicion = busted ? 0f : suspicion,
                hunted = hunted && !busted,
                upgrades = (int[])upgradeLevels.Clone(),
                parts = new List<SavedPart>()
            };

            IReadOnlyList<BuildingPart> parts = world.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                byte[] holes = world.GetHoles(parts[i]);
                if (holes == null) continue;
                data.parts.Add(new SavedPart
                {
                    index = i,
                    bricks = NeonCityWorld.BrickCount(parts[i]),
                    holes = Convert.ToBase64String(holes)
                });
            }

            string path = SaveFile;
            string json = JsonUtility.ToJson(data, true);
            saveWrite = saveWrite.ContinueWith(_ => WriteSave(path, json), TaskScheduler.Default);
        }

        /// <summary>Puts a save on disk. Runs on a worker thread.</summary>
        private void WriteSave(string path, string json)
        {
            try
            {
                string folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

                // Written beside the old file and swapped in, so a crash
                // halfway never leaves half a save.
                string fresh = path + ".tmp";
                File.WriteAllText(fresh, json);
                if (File.Exists(path)) File.Replace(fresh, path, null);
                else File.Move(fresh, path);
                saveFailed = false;
            }
            catch (Exception exception)
            {
                if (!saveFailed)
                    Debug.LogWarning($"Neon City: the game could not be saved ({exception.Message}).");
                saveFailed = true;
            }
        }

        private void UpdateSaving()
        {
            if (!saveDirty) return;
            saveTimer += Time.deltaTime;
            if (saveTimer >= SaveDelay) SaveGame();
        }

        private void OnApplicationQuit()
        {
            SaveIfDirty();
            // Nothing may still be on its way to the disk when the game is gone.
            saveWrite.Wait();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) SaveIfDirty();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) SaveIfDirty();
        }

        // ---- Starting over -----------------------------------------------

        /// <summary>On the title screen, holding Delete wipes the saved game.</summary>
        private void UpdateWipe(Keyboard keyboard)
        {
            bool held = HasProgress && keyboard != null &&
                        (keyboard.deleteKey.isPressed || keyboard.backspaceKey.isPressed);
            wipeHold = held ? wipeHold + Time.deltaTime : 0f;
            if (wipeHold >= WipeHoldTime) WipeSave();
        }

        private void WipeSave()
        {
            wipeHold = 0f;
            credits = 0;
            EmptyBag();
            suspicion = 0f;
            resumeHunt = false;
            bricksTaken = 0;
            Array.Clear(bricksByColor, 0, bricksByColor.Length);
            Array.Clear(upgradeLevels, 0, upgradeLevels.Length);
            targetPart = null;
            targetIndex = -1;
            lastTakenPart = null;
            world.RestoreAllBricks();

            saveDirty = false;
            LastWipeTime = Time.time;
            if (!config.SaveProgress || saveBlocked) return;

            try
            {
                // A write still under way would bring the file back.
                saveWrite.Wait();
                string path = SaveFile;
                File.Delete(path);
                File.Delete(path + ".tmp");
                saveFailed = false;
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Neon City: the saved game could not be deleted ({exception.Message}).");
                // The first change of the new game overwrites it instead.
                saveDirty = true;
            }
        }
    }
}
