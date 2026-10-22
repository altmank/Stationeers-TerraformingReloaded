using System;
using System.Reflection;
using Assets.Scripts;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerraformingReloaded.Comets
{
    /// <summary>
    /// Keeps the sky as the game draws it while a comet show holds the camera's far clip raised.
    ///
    /// The planets, moons and star are drawn by the game's background camera; the main camera draws
    /// the world over them and leaves those pixels empty, at its far clip. Its deferred scattering pass
    /// (AtmosphericScatteringDeferred) puts every pixel at its depth times the far clip, the empty ones
    /// included, so with the far clip raised from 2,500 m to tens of kilometres the sky is scattered
    /// as if it were that far away and the bodies behind it fade out. For as long as the show holds the
    /// far clip, that one pass reads a copy of the depth in which everything past the camera's own far
    /// clip stands at it: the sky reads as in an unmodded game, the ground nearer than that as it is,
    /// and the show, drawn after the pass, is not touched. Local to this machine's camera.
    /// </summary>
    internal sealed class CometSkyDepth
    {
        private static readonly FieldInfo FogMaterial = AccessTools.Field(typeof(AtmosphericScatteringDeferred), "m_fogMaterial");
        private static readonly FieldInfo OrbitalActive = AccessTools.Field(typeof(OrbitalViewController), "_active");
        private static readonly FieldInfo OrbitalBaseFar = AccessTools.Field(typeof(OrbitalViewController), "_baseFarClip");
        private static readonly int DepthTexture = Shader.PropertyToID("_CameraDepthTexture");
        private static readonly int Colour = Shader.PropertyToID("_Color");

        private readonly Camera _camera;
        private readonly float _skyMetres;
        private readonly AtmosphericScatteringDeferred _scattering;
        private readonly Material _original;
        private readonly Material _clamped;
        private readonly Material _plane;
        private readonly Mesh _quad;
        private readonly CommandBuffer _fill;
        private RenderTexture _depth;

        private CometSkyDepth(Camera camera, float skyMetres, AtmosphericScatteringDeferred scattering, Material original, Shader plane)
        {
            _camera = camera;
            _skyMetres = skyMetres;
            _scattering = scattering;
            _original = original;
            _clamped = new Material(original) { name = original.name + " (TR comet sky)", hideFlags = HideFlags.DontSave };
            // Writes the value set in its colour, untouched by blending, only where the camera's depth is past the plane.
            _plane = new Material(plane) { name = "TR comet sky depth", hideFlags = HideFlags.DontSave };
            _plane.SetFloat("_SrcBlend", (float)BlendMode.One);
            _plane.SetFloat("_DstBlend", (float)BlendMode.Zero);
            _plane.SetFloat("_ZWrite", 0f);
            _plane.SetFloat("_ZTest", (float)CompareFunction.LessEqual);
            _plane.SetFloat("_Cull", (float)CullMode.Off);
            _quad = new Mesh
            {
                name = "TR comet sky plane",
                hideFlags = HideFlags.DontSave,
                vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) },
                colors = new[] { Color.white, Color.white, Color.white, Color.white },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            _fill = new CommandBuffer { name = "TR comet sky depth" };
            _camera.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, _fill);
            Camera.onPreCull += PreCull;
            FogMaterial.SetValue(_scattering, _clamped);
        }

        /// <summary>
        /// The far clip the camera has on the ground, before anything raised it: the game's orbital view
        /// raises it too once the player is high enough, and keeps what it found to put back.
        /// </summary>
        public static float GroundFar(Camera camera)
        {
            return OrbitalActive?.GetValue(null) is bool active && active && OrbitalBaseFar?.GetValue(null) is float held && held > 0f
                ? held
                : camera.farClipPlane;
        }

        /// <summary>
        /// Puts the ground far clip back where the game's orbital view would otherwise restore the show's
        /// raised one when the player comes back down.
        /// </summary>
        public static void ForgetRaisedFar(float groundFar)
        {
            if (OrbitalActive?.GetValue(null) is bool active && active && OrbitalBaseFar?.GetValue(null) is float held && held > groundFar)
            {
                OrbitalBaseFar.SetValue(null, groundFar);
            }
        }

        /// <summary>Starts keeping the sky at <paramref name="skyMetres"/>, or says why it cannot and keeps nothing.</summary>
        public static CometSkyDepth Hold(Camera camera, float skyMetres)
        {
            AtmosphericScatteringDeferred scattering = camera.GetComponent<AtmosphericScatteringDeferred>();
            Shader plane = Shader.Find("Hidden/Internal-Colored");
            Material original = scattering != null && FogMaterial != null ? FogMaterial.GetValue(scattering) as Material : null;
            bool deferred = camera.actualRenderingPath == RenderingPath.DeferredShading;
            if (original == null || plane == null || !deferred)
            {
                Log.Info("[TR comet] the sky's scattering is kept as it is: " + (FogMaterial == null ? "the scattering pass's material field is gone"
                    : scattering == null ? "this camera has no scattering pass"
                    : original == null ? "the scattering pass has no material yet"
                    : plane == null ? "Hidden/Internal-Colored is not in this build"
                    : "this camera does not render deferred, so the depth it would copy is not there"));
                return null;
            }
            Log.Info(string.Format(System.Globalization.CultureInfo.InvariantCulture, "[TR comet] the sky's scattering is held at {0:N0} m while the show raises the far clip", skyMetres));
            return new CometSkyDepth(camera, skyMetres, scattering, original, plane);
        }

        /// <summary>Hands the scattering pass its own depth back and lets go of everything made here.</summary>
        public void Release()
        {
            Camera.onPreCull -= PreCull;
            if (_scattering != null && ReferenceEquals(FogMaterial.GetValue(_scattering), _clamped))
            {
                FogMaterial.SetValue(_scattering, _original);
            }
            if (_camera != null)
            {
                _camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, _fill);
            }
            _fill.Release();
            if (_depth != null)
            {
                _depth.Release();
                UnityEngine.Object.Destroy(_depth);
            }
            UnityEngine.Object.Destroy(_clamped);
            UnityEngine.Object.Destroy(_plane);
            UnityEngine.Object.Destroy(_quad);
        }

        /// <summary>
        /// Rebuilt for every frame of this camera once it has moved: the copy of the depth, then a plane
        /// square to the view at the ground far clip that writes that far clip's depth wherever the
        /// camera's depth lies beyond it.
        /// </summary>
        private void PreCull(Camera camera)
        {
            if (camera != _camera)
            {
                return;
            }
            try
            {
                int width = camera.pixelWidth;
                int height = camera.pixelHeight;
                if (_depth == null || _depth.width != width || _depth.height != height)
                {
                    if (_depth != null)
                    {
                        _depth.Release();
                        UnityEngine.Object.Destroy(_depth);
                    }
                    _depth = new RenderTexture(width, height, 0, RenderTextureFormat.RFloat) { name = "TR comet sky depth", filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave };
                    _depth.Create();
                    _clamped.SetTexture(DepthTexture, _depth);
                }
                float sky = Mathf.Min(_skyMetres, camera.farClipPlane);
                Vector4 clip = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * new Vector4(0f, 0f, -sky, 1f);
                _plane.SetVector(Colour, new Vector4(clip.z / clip.w, 0f, 0f, 1f));
                float half = 2f * sky * Mathf.Tan(0.5f * camera.fieldOfView * Mathf.Deg2Rad);
                Matrix4x4 square = camera.cameraToWorldMatrix * Matrix4x4.TRS(new Vector3(0f, 0f, -sky), Quaternion.identity, new Vector3(half * camera.aspect, half, 1f));
                _fill.Clear();
                _fill.Blit(BuiltinRenderTextureType.ResolvedDepth, _depth);
                _fill.SetRenderTarget(_depth, BuiltinRenderTextureType.CameraTarget);
                _fill.DrawMesh(_quad, square, _plane, 0, 0);
                _fill.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            }
            catch (Exception e)
            {
                Log.Warn("[TR comet] the sky's scattering went back to the game's own: " + e.Message);
                _fill.Clear();
                FogMaterial.SetValue(_scattering, _original);
                Camera.onPreCull -= PreCull;
            }
        }
    }
}
