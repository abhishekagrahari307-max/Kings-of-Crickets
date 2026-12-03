// Kings of Cricket — broadcast-style camera: bowling anchor (Z -16, Y 5.5), batting anchor (Z +14.5, Y 3.2),
// follow-ball after the shot, and a wide view for big hits. Smooth damped transitions, portrait-friendly FOV.
using KingsOfCricket.Core;
using UnityEngine;

namespace KingsOfCricket.Gameplay
{
    public enum CamMode { Bowling, Batting, FollowBall, Wide }

    [RequireComponent(typeof(Camera))]
    public sealed class MatchCameraController : MonoBehaviour
    {
        public CamMode Mode = CamMode.Batting;
        public Transform Ball;
        [Range(1f, 20f)] public float Damping = 6f;

        Camera _cam;
        Vector3 _vel;
        float _shake;

        void Awake()
        {
            _cam = GetComponent<Camera>();
            _cam.nearClipPlane = 0.1f;
            _cam.farClipPlane = 600f;
        }

        public void SetMode(CamMode m, bool snap = false)
        {
            Mode = m;
            if (snap) { GetTarget(out var p, out var look); transform.position = p; transform.LookAt(look); _vel = Vector3.zero; }
        }

        public void Shake(float amount) => _shake = Mathf.Max(_shake, amount);

        void GetTarget(out Vector3 pos, out Vector3 look)
        {
            // Portrait screens are narrow: widen vertical FOV a bit as aspect drops.
            float portrait = Mathf.Clamp01((1.0f - _cam.aspect) / 0.55f);
            switch (Mode)
            {
                case CamMode.Bowling:
                    _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, Mathf.Lerp(38f, 52f, portrait), Time.deltaTime * 4f);
                    pos = GameConstants.BowlingCamPos; look = new Vector3(0, 0.6f, GameConstants.StrikerZ - 2f);
                    break;
                case CamMode.FollowBall:
                {
                    var b = Ball != null ? Ball.position : Vector3.zero;
                    var flat = new Vector3(b.x, 0, b.z);
                    var fromStriker = flat - new Vector3(0, 0, GameConstants.StrikerZ);
                    var dir = fromStriker.sqrMagnitude > 1f ? fromStriker.normalized : Vector3.back;
                    // stay behind and above the ball, looking along its path
                    pos = flat - dir * 14f + Vector3.up * (7f + b.y * 0.5f);
                    pos = Vector3.ClampMagnitude(pos, GameConstants.BoundaryRadius + 20f);
                    look = b + dir * 4f;
                    _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, Mathf.Lerp(50f, 62f, portrait), Time.deltaTime * 3f);
                    break;
                }
                case CamMode.Wide:
                    pos = new Vector3(0, 48f, GameConstants.StrikerZ + 38f); look = new Vector3(0, 0, -15f);
                    _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, Mathf.Lerp(55f, 70f, portrait), Time.deltaTime * 3f);
                    break;
                default: // Batting
                    _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, Mathf.Lerp(36f, 50f, portrait), Time.deltaTime * 4f);
                    pos = GameConstants.BattingCamPos; look = new Vector3(0, 1.0f, GameConstants.BowlerEndZ + 2f);
                    break;
            }
        }

        void LateUpdate()
        {
            GetTarget(out var pos, out var look);
            float smooth = Mode == CamMode.FollowBall ? 0.18f : 1f / Damping;
            transform.position = Vector3.SmoothDamp(transform.position, pos, ref _vel, smooth);
            var want = Quaternion.LookRotation(look - transform.position);
            transform.rotation = Quaternion.Slerp(transform.rotation, want, Time.deltaTime * (Mode == CamMode.FollowBall ? 10f : 6f));
            if (_shake > 0.001f)
            {
                transform.position += Random.insideUnitSphere * _shake;
                _shake = Mathf.MoveTowards(_shake, 0, Time.deltaTime * 0.6f);
            }
        }
    }
}
