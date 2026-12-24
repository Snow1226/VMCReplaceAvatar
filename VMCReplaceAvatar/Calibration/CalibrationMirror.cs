using UnityEngine;
using UnityEngine.UI;
using VMC;
using VMCReplaceAvatar.Motion;
using Object = UnityEngine.Object;

namespace VMCReplaceAvatar.Calibration
{
    internal sealed class CalibrationMirror : System.IDisposable
    {
        internal GameObject Model { get; }
        internal string CameraState => camera == null ? "destroyed" :
            $"position={camera.transform.position}, rotation={camera.transform.rotation}, size={camera.orthographicSize}, near={camera.nearClipPlane}, far={camera.farClipPlane}";
        private readonly Transform head, hips, leftFoot, rightFoot;
        private readonly Transform screen;
        private readonly Camera camera;
        private readonly RenderTexture texture;
        private static readonly Vector3 MirrorDirection = Vector3.forward;
        private readonly System.Type spoutMirrorType;
        private Renderer spoutMirror;
        private float nextMirrorSearch;

        internal CalibrationMirror(GameObject model, int layer)
        {
            Model = model;
            // VMCSpout is optional. Resolve only the already loaded plugin.
            foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "VMCSpout") continue;
                spoutMirrorType = assembly.GetType("VMCSpout.MirrorPlane");
                break;
            }
            var animator = model.GetComponent<Animator>();
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);

            // Use the initial head position, independent of gaze direction.
            var hmd = TrackingPointManager.Instance?.GetHmdTrackingPoint()?.TargetTransform;
            var viewer = hmd != null ? hmd : head;

            texture = new RenderTexture(1024, 1024, 24) { name = "Calibration mirror" };
            var root = new GameObject("Calibration mirror", typeof(RectTransform), typeof(Canvas));
            root.layer = layer;
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var image = root.AddComponent<RawImage>();
            image.texture = texture;
            image.uvRect = new Rect(1, 0, -1, 1);
            image.raycastTarget = false;
            screen = root.transform;
            image.rectTransform.sizeDelta = Vector2.one * 1.65f;
            var origin = ScaleSync.IsFinite(viewer.position) ? viewer.position : head.position;
            screen.SetPositionAndRotation(origin + MirrorDirection * 1.7f - Vector3.up * 0.42f,
                Quaternion.LookRotation(MirrorDirection));

            camera = new GameObject("Calibration mirror camera").AddComponent<Camera>();
            camera.enabled = false;
            camera.stereoTargetEye = StereoTargetEyeMask.None;
            camera.targetTexture = texture;
            camera.depth = -100;
            camera.orthographic = true;
            camera.aspect = 1;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.1f, 0.14f, 0.19f);
            int mask = 0;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
                mask |= 1 << renderer.gameObject.layer;
            camera.cullingMask = mask & ~(1 << layer);
        }

        internal void Render()
        {
            if (!ScaleSync.IsFinite(head.position) || !ScaleSync.IsFinite(hips.position) ||
                !ScaleSync.IsFinite(leftFoot.position) || !ScaleSync.IsFinite(rightFoot.position)) return;
            float floor = Mathf.Min(leftFoot.position.y, rightFoot.position.y);
            float height = Mathf.Max(0.1f, head.position.y - floor);
            var center = hips.position;
            center.y = floor + height * 0.53f;
            camera.orthographicSize = height * 0.72f;
            // Keep the screen behind the camera so it never captures itself.
            float distance = Mathf.Min(1.5f, Vector3.Dot(screen.position - center, MirrorDirection) - 0.05f);
            camera.transform.SetPositionAndRotation(center + MirrorDirection * distance, Quaternion.LookRotation(-MirrorDirection));

            // VMCSpout places its mirror on the avatar layer. Exclude only that renderer
            // from this pass so OnWillRenderObject cannot start an oblique reflection.
            if (spoutMirrorType != null && spoutMirror == null && Time.unscaledTime >= nextMirrorSearch)
            {
                nextMirrorSearch = Time.unscaledTime + 0.5f;
                var plane = Object.FindObjectOfType(spoutMirrorType) as Component;
                if (plane != null) spoutMirror = plane.GetComponent<Renderer>();
            }

            var surface = spoutMirror;
            bool hide = surface != null && !surface.forceRenderingOff;
            try
            {
                if (hide) surface.forceRenderingOff = true;
                camera.Render();
            }
            finally
            {
                if (hide && surface != null) surface.forceRenderingOff = false;
            }
        }

        public void Dispose()
        {
            camera.enabled = false;
            camera.targetTexture = null;
            screen.gameObject.SetActive(false);
            Object.Destroy(camera.gameObject);
            Object.Destroy(screen.gameObject);
            texture.Release();
            Object.Destroy(texture);
        }
    }
}
