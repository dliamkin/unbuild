using System.Collections.Generic;
using UnityEngine;

namespace NeonCity
{
    /// <summary>
    /// A point of coloured light picked up by the surface shaders. These are not
    /// Unity lights: the shaders loop over a small global array instead.
    /// </summary>
    public struct NeonLight
    {
        public Vector3 Position;

        /// <summary>Linear RGB multiplied by intensity.</summary>
        public Vector3 Color;

        /// <summary>Distance in metres at which the contribution reaches zero.</summary>
        public float Range;

        /// <summary>Unit direction the light mostly shines in. Ignored when Focus is 0.</summary>
        public Vector3 Direction;

        /// <summary>0 shines all round, 1 lights only the side Direction points to.</summary>
        public float Focus;

        /// <summary>Size of the emitter in metres. Keeps nearby surfaces from blowing out.</summary>
        public float Radius;

        public NeonLight(Vector3 position, Vector3 color, float range, float radius = 0.5f)
        {
            Position = position;
            Color = color;
            Range = range;
            Direction = Vector3.up;
            Focus = 0f;
            Radius = radius;
        }

        public NeonLight(Vector3 position, Vector3 color, float range, float radius,
                         Vector3 direction, float focus)
        {
            Position = position;
            Color = color;
            Range = range;
            Direction = direction;
            Focus = focus;
            Radius = radius;
        }
    }

    /// <summary>
    /// Collects the city's light sources and uploads the ones that matter for
    /// the current view. Static lights (signs) are registered once; dynamic
    /// lights (strobes, the take effect) are submitted again every frame.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(900)]
    public sealed class NeonCityLights : MonoBehaviour
    {
        /// <summary>Matches NEON_MAX_LIGHTS in NeonCommon.hlsl.</summary>
        public const int MaxLights = 16;

        private const int MaxDynamic = 8;

        private static readonly int LightPositionsId = Shader.PropertyToID("_NeonLightPosRange");
        private static readonly int LightColorsId = Shader.PropertyToID("_NeonLightColor");
        private static readonly int LightDirectionsId = Shader.PropertyToID("_NeonLightDir");
        private static readonly int LightCountId = Shader.PropertyToID("_NeonLightCount");

        private readonly List<NeonLight> staticLights = new List<NeonLight>();
        private readonly List<NeonLight> dynamicLights = new List<NeonLight>();
        private readonly Vector4[] positions = new Vector4[MaxLights];
        private readonly Vector4[] colors = new Vector4[MaxLights];
        private readonly Vector4[] directions = new Vector4[MaxLights];
        private readonly int[] nearest = new int[MaxLights + 1];
        private readonly float[] nearestDistance = new float[MaxLights + 1];
        private NeonCityConfig config;

        public int StaticCount => staticLights.Count;

        public void Initialize(NeonCityConfig cityConfig)
        {
            config = cityConfig;
            Upload(0);
        }

        /// <summary>Registers lights that never move. Call once per owner.</summary>
        public void AddStatic(IEnumerable<NeonLight> lights)
        {
            staticLights.AddRange(lights);
        }

        /// <summary>
        /// Adds a light for this frame only. Call from Update, or from a
        /// LateUpdate that runs before this component.
        /// </summary>
        public void Submit(Vector3 position, Vector3 color, float range, float radius = 0.5f)
        {
            Submit(new NeonLight(position, color, range, radius));
        }

        public void Submit(NeonLight light)
        {
            if (dynamicLights.Count < MaxDynamic && light.Range > 0f)
                dynamicLights.Add(light);
        }

        private void LateUpdate()
        {
            if (config == null) return;

            int count = 0;
            if (config.LocalLights)
            {
                foreach (NeonLight light in dynamicLights)
                    Write(count++, light, 1f);

                Camera viewer = Camera.main;
                if (viewer != null)
                    count = AddNearestStatic(viewer.transform.position, count);
            }
            dynamicLights.Clear();
            Upload(count);
        }

        /// <summary>
        /// Fills the remaining slots with the static lights nearest the viewer.
        /// Each light fades out before it drops off the end of the list or
        /// leaves the view distance, so nothing pops.
        /// </summary>
        private int AddNearestStatic(Vector3 viewer, int count)
        {
            int slots = MaxLights - count;
            if (slots <= 0 || staticLights.Count == 0) return count;

            float maxDistance = config.LightViewDistance;
            int found = 0;
            int keep = slots + 1;
            for (int i = 0; i < staticLights.Count; i++)
            {
                NeonLight light = staticLights[i];
                // Distance to the edge of the light's reach, not its centre. It is
                // negative inside the reach, which keeps lights the viewer stands in
                // ordered among themselves.
                float distance = Vector3.Distance(viewer, light.Position) - light.Range;
                if (distance >= maxDistance) continue;
                if (found == keep && distance >= nearestDistance[found - 1]) continue;

                int slot = found < keep ? found++ : found - 1;
                while (slot > 0 && nearestDistance[slot - 1] > distance)
                {
                    nearest[slot] = nearest[slot - 1];
                    nearestDistance[slot] = nearestDistance[slot - 1];
                    slot--;
                }
                nearest[slot] = i;
                nearestDistance[slot] = distance;
            }

            // The first light that did not fit sets where the fade must end.
            float cutoff = found > slots ? nearestDistance[slots] : maxDistance;
            float fadeBand = Mathf.Max(1f, cutoff * 0.25f);
            int used = Mathf.Min(found, slots);
            for (int i = 0; i < used; i++)
            {
                float weight = Mathf.Clamp01((cutoff - nearestDistance[i]) / fadeBand);
                if (weight <= 0f) continue;
                Write(count++, staticLights[nearest[i]], weight * weight * (3f - 2f * weight));
            }
            return count;
        }

        private void Write(int index, NeonLight light, float weight)
        {
            float range = Mathf.Max(light.Range, 0.01f);
            float radius = Mathf.Max(light.Radius, 0.05f);
            positions[index] = new Vector4(light.Position.x, light.Position.y, light.Position.z,
                                           1f / (range * range));
            colors[index] = new Vector4(light.Color.x * weight, light.Color.y * weight,
                                        light.Color.z * weight, radius * radius);
            directions[index] = new Vector4(light.Direction.x, light.Direction.y,
                                            light.Direction.z, Mathf.Clamp01(light.Focus));
        }

        private void Upload(int count)
        {
            for (int i = count; i < MaxLights; i++)
            {
                positions[i] = new Vector4(0f, -1000f, 0f, 1f);
                colors[i] = new Vector4(0f, 0f, 0f, 1f);
                directions[i] = new Vector4(0f, 1f, 0f, 0f);
            }
            Shader.SetGlobalVectorArray(LightPositionsId, positions);
            Shader.SetGlobalVectorArray(LightColorsId, colors);
            Shader.SetGlobalVectorArray(LightDirectionsId, directions);
            Shader.SetGlobalInteger(LightCountId, count);
        }
    }
}
