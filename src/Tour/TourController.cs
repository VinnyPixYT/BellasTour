using System;
using System.Collections.Generic;
using BellasTour.Util;
using Photon.Pun;
using Photon.Realtime;
using Strobotnik.Klattersynth;
using TMPro;
using UnityEngine;
using UnityEngine.AI;

namespace BellasTour.Tour
{
    public enum TourPhase
    {
        None,
        Intro,
        Tour,
        Outro
    }

    public sealed class TourController : MonoBehaviour
    {
        public static readonly EnemyTricycle.State TourState = (EnemyTricycle.State)99;

        private static readonly List<TourController> Instances = new List<TourController>();

        private EnemyTricycle _tricycle;
        private Enemy _enemy;
        private PhotonView _view;
        private Rigidbody _body;
        private EnemyRigidbody _enemyBody;
        private EnemyNavMeshAgent _navAgentManager;
        private NavMeshAgent _navAgent;

        private TourPhase _phase = TourPhase.None;
        private PlayerAvatar _rider;
        private int _riderViewId;
        private float _phaseTime;
        private float _introDuration;
        private float _outroDuration;
        private bool _isMaster;
        private bool _cancelRequested;

        private List<Vector3> _route;
        private int _routeIndex;
        private float _tourTime;
        private float _baselineSpeed;
        private float _baselineAcceleration;
        private bool _baselineCaptured;
        private float _stuckCheckTimer;
        private int _stuckAttempts;
        private Vector3 _lastStuckPosition;

        private bool _seatReady;
        private Vector3 _seatLocal;
        private float _stepWidth;
        private float _stepDepth;
        private GameObject _rearStep;

        private bool _localRiderLocked;
        private PlayerTumble _localTumble;
        private bool _cameraOverrideActive;
        private float _introBlend;
        private Vector3 _introStartCameraPosition;
        private Vector3 _initialCameraPosition;

        private AudioSource _voiceOutput;
        private Speech _speech;
        private GameObject _speechObject;
        private readonly Dictionary<string, AudioClip> _clipCache = new Dictionary<string, AudioClip>();

        private GameObject _subtitleObject;
        private TextMeshProUGUI _subtitleText;
        private float _subtitleHideAt;

        public TourPhase Phase => _phase;

        private void Awake()
        {
            EnsureReferences();
            Instances.Add(this);
        }

        private void OnDestroy()
        {
            Instances.Remove(this);
            if (_localRiderLocked)
            {
                ReleaseLocalRiderIfNeeded();
            }

            if (_subtitleObject != null)
            {
                Destroy(_subtitleObject);
            }
        }

        private void EnsureReferences()
        {
            if (_tricycle == null)
            {
                _tricycle = GetComponent<EnemyTricycle>();
            }

            if (_enemy == null)
            {
                _enemy = GetComponent<Enemy>();
            }

            if (_view == null)
            {
                _view = GetComponent<PhotonView>();
            }

            if (_body == null && _tricycle != null)
            {
                _body = _tricycle.rb;
            }

            if (_body == null)
            {
                _body = GetComponent<Rigidbody>();
            }

            if (_enemyBody == null)
            {
                _enemyBody = ReflectionHelper.GetField<EnemyRigidbody>(_enemy, "Rigidbody");
            }

            if (_navAgentManager == null)
            {
                _navAgentManager = ReflectionHelper.GetField<EnemyNavMeshAgent>(_enemy, "NavMeshAgent");
            }

            if (_navAgent == null)
            {
                _navAgent = ReflectionHelper.GetField<NavMeshAgent>(_navAgentManager, "Agent");
            }
        }

        public static bool AnyActiveRider(int playerViewId)
        {
            for (int i = 0; i < Instances.Count; i++)
            {
                TourController controller = Instances[i];
                if (controller != null && controller._phase != TourPhase.None && controller._phase != TourPhase.Outro && controller._riderViewId == playerViewId)
                {
                    return true;
                }
            }

            return false;
        }

        public bool AllowsNativeStateChange(EnemyTricycle.State newState)
        {
            if (_phase == TourPhase.None || _phase == TourPhase.Outro)
            {
                return true;
            }

            if (newState == TourState)
            {
                return true;
            }

            return newState == EnemyTricycle.State.Despawn || newState == EnemyTricycle.State.TeleportOut;
        }

        public void HandleNativeStateApplied(EnemyTricycle.State newState)
        {
            if (newState != EnemyTricycle.State.Despawn && newState != EnemyTricycle.State.TeleportOut)
            {
                return;
            }

            if (_phase == TourPhase.None)
            {
                return;
            }

            ReleaseLocalRiderIfNeeded();
            StopVoiceAndSubtitle();
            ResetTourState();
        }

        public void BeginTour(PlayerAvatar target)
        {
            EnsureReferences();
            if (_phase != TourPhase.None || target == null || _tricycle == null || _view == null)
            {
                return;
            }

            _isMaster = SemiFunc.IsMasterClientOrSingleplayer();
            if (!_isMaster)
            {
                return;
            }

            _rider = target;
            _riderViewId = target.photonView != null && target.photonView.ViewID != 0 ? target.photonView.ViewID : -1;
            float introDuration = ResolveIntroDuration();
            EnsureSeatOnMaster();

            if (SemiFunc.IsMultiplayer())
            {
                _view.RPC(
                    "BellasTourStartRPC",
                    RpcTarget.All,
                    _riderViewId,
                    introDuration,
                    _seatLocal.x,
                    _seatLocal.y,
                    _seatLocal.z,
                    _stepWidth,
                    _stepDepth);
            }
            else
            {
                BellasTourStartRPC(_riderViewId, introDuration, _seatLocal.x, _seatLocal.y, _seatLocal.z, _stepWidth, _stepDepth);
            }

            ReflectionHelper.InvokePrivateMethod(_tricycle, "SetState", TourState);
        }

        private float ResolveIntroDuration()
        {
            float configured = Mathf.Max(0.5f, BellasTourPlugin.Settings.IntroDelay.Value);
            AudioClip clip = GetOrCreateClip(BellasTourPlugin.Settings.IntroLine.Value);
            if (clip != null)
            {
                configured = Mathf.Max(configured, clip.length + 0.55f);
            }

            return Mathf.Clamp(configured, 0.8f, 12f);
        }

        [PunRPC]
        private void BellasTourStartRPC(
            int playerViewId,
            float introSeconds,
            float seatX,
            float seatY,
            float seatZ,
            float stepWidth,
            float stepDepth,
            PhotonMessageInfo info = default)
        {
            if (!SemiFunc.MasterOnlyRPC(info))
            {
                return;
            }

            EnsureReferences();
            if (_tricycle == null)
            {
                return;
            }

            if (_phase == TourPhase.Outro)
            {
                ResetTourState();
            }

            if (_phase != TourPhase.None)
            {
                return;
            }

            _phase = TourPhase.Intro;
            _phaseTime = 0f;
            _tourTime = 0f;
            _introDuration = Mathf.Max(0.5f, introSeconds);
            _riderViewId = playerViewId;
            _rider = ResolvePlayer(playerViewId);
            _isMaster = SemiFunc.IsMasterClientOrSingleplayer();
            _cancelRequested = false;
            _localRiderLocked = false;
            _localTumble = null;
            _cameraOverrideActive = false;
            _route = null;
            _routeIndex = 0;
            _baselineCaptured = false;

            ApplySeat(new Vector3(seatX, seatY, seatZ), stepWidth, stepDepth);

            string line = BellasTourPlugin.Settings.IntroLine.Value;
            float clipLength;
            PlayVoiceLine(line, out clipLength);
            ShowSubtitle(line, Mathf.Max(_introDuration, clipLength + 0.5f));

            if (_isMaster)
            {
                PrepareDriveOnMaster();
            }

            BellasTourPlugin.Log.LogInfo($"Tour started for player view {playerViewId} (intro {_introDuration:0.00}s).");
        }

        [PunRPC]
        private void BellasTourDriveRPC(PhotonMessageInfo info = default)
        {
            if (!SemiFunc.MasterOnlyRPC(info) || _phase != TourPhase.Intro)
            {
                return;
            }

            _phase = TourPhase.Tour;
            _phaseTime = 0f;
            _tourTime = 0f;
            _stuckCheckTimer = 0f;
            _stuckAttempts = 0;

            if (!_isMaster)
            {
                return;
            }

            if (_route == null || _route.Count == 0 || _navAgentManager == null || _navAgent == null || !_navAgent.enabled || !_navAgent.isOnNavMesh)
            {
                EndTour(true);
                return;
            }

            float speed = BellasTourPlugin.Settings.TourSpeed.Value;
            _navAgentManager.UpdateAgent(speed, Mathf.Max(4f, speed * 1.8f));
            _navAgentManager.SetDestination(_route[0]);
            _lastStuckPosition = _body != null ? _body.position : transform.position;
        }

        [PunRPC]
        private void BellasTourEndRPC(bool completed, PhotonMessageInfo info = default)
        {
            if (!SemiFunc.MasterOnlyRPC(info) || _phase == TourPhase.None || _phase == TourPhase.Outro)
            {
                return;
            }

            _phase = TourPhase.Outro;
            _phaseTime = 0f;
            _outroDuration = 0.7f;
            _cancelRequested = false;

            ReleaseLocalRiderIfNeeded();

            if (completed)
            {
                string line = BellasTourPlugin.Settings.OutroLine.Value;
                float clipLength;
                PlayVoiceLine(line, out clipLength);
                ShowSubtitle(line, Mathf.Max(2.4f, clipLength + 0.6f));
                _outroDuration = Mathf.Max(1.8f, clipLength + 0.8f);
            }

            if (_isMaster)
            {
                FinishDriveOnMaster();
                if (_tricycle != null && _tricycle.gameObject.activeInHierarchy)
                {
                    ReflectionHelper.InvokePrivateMethod(_tricycle, "SetState", EnemyTricycle.State.Idle);
                }
            }

            BellasTourPlugin.Log.LogInfo(completed ? "Bella finished the tour." : "Bella's tour was cancelled.");
        }

        [PunRPC]
        private void BellasTourCancelRPC(PhotonMessageInfo info = default)
        {
            EnsureReferences();
            if (!_isMaster || (_phase != TourPhase.Intro && _phase != TourPhase.Tour))
            {
                return;
            }

            if (SemiFunc.IsMultiplayer() && info.Sender != null)
            {
                if (_rider == null)
                {
                    _rider = ResolvePlayer(_riderViewId);
                }

                PhotonView riderView = _rider != null ? _rider.photonView : null;
                if (riderView == null || info.Sender != riderView.Owner)
                {
                    return;
                }
            }

            EndTour(false);
        }

        private void PrepareDriveOnMaster()
        {
            _baselineCaptured = false;
            if (_navAgentManager == null || _navAgent == null)
            {
                _route = new List<Vector3>();
                return;
            }

            _baselineSpeed = _navAgent.speed;
            _baselineAcceleration = _navAgent.acceleration;
            _baselineCaptured = true;
            _route = BuildTourRouteOnMaster();
            _routeIndex = 0;
            BellasTourPlugin.Log.LogInfo($"Built tour route with {_route.Count} waypoint(s).");
        }

        private void FinishDriveOnMaster()
        {
            if (_navAgentManager != null)
            {
                _navAgentManager.ResetPath();
            }

            if (_navAgent != null && _baselineCaptured)
            {
                _navAgent.speed = _baselineSpeed;
                _navAgent.acceleration = _baselineAcceleration;
            }

            if (_body != null && !_body.isKinematic)
            {
                _body.linearVelocity = Vector3.zero;
                _body.angularVelocity = Vector3.zero;
            }

            _baselineCaptured = false;
        }

        private void SendDrive()
        {
            if (SemiFunc.IsMultiplayer())
            {
                _view.RPC("BellasTourDriveRPC", RpcTarget.All);
            }
            else
            {
                BellasTourDriveRPC();
            }
        }

        private void EndTour(bool completed)
        {
            if (!_isMaster || (_phase != TourPhase.Intro && _phase != TourPhase.Tour))
            {
                return;
            }

            if (SemiFunc.IsMultiplayer())
            {
                _view.RPC("BellasTourEndRPC", RpcTarget.All, completed);
            }
            else
            {
                BellasTourEndRPC(completed);
            }
        }

        private void Update()
        {
            if (_phase == TourPhase.None)
            {
                UpdateSubtitle();
                return;
            }

            _phaseTime += Time.deltaTime;
            EnsureReferences();

            if (_rider == null && _riderViewId > 0)
            {
                _rider = ResolvePlayer(_riderViewId);
            }

            if (_phase != TourPhase.Outro && IsLocalRider(_rider) && !IsRiderUsable(_rider) && !_cancelRequested)
            {
                _cancelRequested = true;
                if (_isMaster)
                {
                    EndTour(false);
                }
                else if (_view != null)
                {
                    _view.RPC("BellasTourCancelRPC", RpcTarget.MasterClient);
                }
            }

            if (_phase == TourPhase.Intro)
            {
                if (_isMaster && _phaseTime >= _introDuration)
                {
                    SendDrive();
                }
            }
            else if (_phase == TourPhase.Tour)
            {
                if (_isMaster)
                {
                    _tourTime += Time.deltaTime;
                    if (_tourTime > Mathf.Max(10f, BellasTourPlugin.Settings.MaxTourSeconds.Value))
                    {
                        EndTour(true);
                    }
                    else
                    {
                        DriveTourOnMaster();
                    }
                }
            }
            else if (_phase == TourPhase.Outro)
            {
                if (_phaseTime >= _outroDuration)
                {
                    FinishOutro();
                }
            }

            UpdateSubtitle();
        }

        private void LateUpdate()
        {
            if (_phase != TourPhase.Intro && _phase != TourPhase.Tour)
            {
                if (_cameraOverrideActive)
                {
                    ClearCameraOverride();
                }

                return;
            }

            EnsureReferences();
            if (_rider == null)
            {
                _rider = ResolvePlayer(_riderViewId);
            }

            if (!IsLocalRider(_rider) || !IsRiderUsable(_rider))
            {
                return;
            }

            LockLocalRider();

            if (_phase == TourPhase.Intro)
            {
                ApplyIntroCamera();
            }
            else if (_cameraOverrideActive)
            {
                ClearCameraOverride();
            }
        }

        private void FinishOutro()
        {
            ResetTourState();
        }

        private void ResetTourState()
        {
            _phase = TourPhase.None;
            _phaseTime = 0f;
            _rider = null;
            _riderViewId = 0;
            _route = null;
            _routeIndex = 0;
            _cancelRequested = false;
            _localRiderLocked = false;
            _localTumble = null;
            _cameraOverrideActive = false;
            if (_voiceOutput != null)
            {
                _voiceOutput.Stop();
            }
        }

        private static PlayerAvatar ResolvePlayer(int viewId)
        {
            if (viewId < 0)
            {
                PlayerController controller = PlayerController.instance;
                return controller != null && controller.playerAvatarScript != null ? controller.playerAvatarScript : PlayerAvatar.instance;
            }

            if (viewId == 0)
            {
                return null;
            }

            PhotonView view = PhotonView.Find(viewId);
            if (view != null)
            {
                PlayerAvatar avatar = view.GetComponent<PlayerAvatar>();
                if (avatar == null)
                {
                    avatar = view.GetComponentInParent<PlayerAvatar>();
                }

                if (avatar != null)
                {
                    return avatar;
                }
            }

            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    PlayerAvatar avatar = players[i];
                    if (avatar != null && avatar.photonView != null && avatar.photonView.ViewID == viewId)
                    {
                        return avatar;
                    }
                }
            }

            return null;
        }

        private static bool IsLocalRider(PlayerAvatar avatar)
        {
            if (avatar == null)
            {
                return false;
            }

            if (avatar == PlayerAvatar.instance)
            {
                return true;
            }

            PlayerController controller = PlayerController.instance;
            if (controller != null && controller.playerAvatarScript == avatar)
            {
                return true;
            }

            return avatar.photonView != null && avatar.photonView.IsMine;
        }

        private static bool IsRiderUsable(PlayerAvatar avatar)
        {
            if (avatar == null || !avatar.gameObject.activeInHierarchy)
            {
                return false;
            }

            if (ReflectionHelper.GetField<bool>(avatar, "isDisabled"))
            {
                return false;
            }

            PlayerHealth health = avatar.playerHealth;
            return health == null || ReflectionHelper.GetField<int>(health, "health") > 0;
        }

        private void LockLocalRider()
        {
            PlayerController controller = PlayerController.instance;
            if (controller == null || controller.playerAvatarScript != _rider)
            {
                return;
            }

            if (!_localRiderLocked)
            {
                _localRiderLocked = true;
                _localTumble = ReflectionHelper.GetField<PlayerTumble>(_rider, "tumble");
                _initialCameraPosition = GetCurrentCameraPosition(controller);

                PhysGrabber grabber = controller.playerAvatarScript.physGrabber;
                if (grabber != null)
                {
                    grabber.ReleaseObject(-1, 0.1f);
                    grabber.OverrideGrabDisable(0.2f);
                }

                ReflectionHelper.SetField(controller, "toggleCrouch", false);
                ReflectionHelper.SetField(controller, "toggleSprint", false);
                ReflectionHelper.SetField(controller, "Crouching", false);
                ReflectionHelper.SetField(controller, "Crawling", false);
                ReflectionHelper.SetField(controller, "Sliding", false);
                ReflectionHelper.SetField(controller, "sprinting", false);
                ReflectionHelper.SetField(controller, "moving", false);
                controller.playerAvatarScript.UpdateState(false, false, false, false, false);
            }

            if (_localTumble != null && ReflectionHelper.GetField<bool>(_rider, "isTumbling"))
            {
                if (SemiFunc.IsMasterClientOrSingleplayer())
                {
                    _localTumble.TumbleSet(false, false, true);
                }
                else
                {
                    _localTumble.TumbleRequest(false, false);
                }
            }

            controller.InputDisable(0.15f);
            controller.Kinematic(0.12f);
            controller.OverrideDisableTurn(0.15f);

            PhysGrabber localGrabber = controller.playerAvatarScript.physGrabber;
            if (localGrabber != null)
            {
                localGrabber.OverrideGrabDisable(0.15f);
            }

            if (controller.col != null)
            {
                controller.col.enabled = false;
            }

            if (controller.CollisionController != null)
            {
                ReflectionHelper.SetField(controller.CollisionController, "fallDistance", 0f);
            }

            Vector3 seatPosition = GetSeatWorldPosition(out Quaternion seatRotation);
            if (controller.rb != null)
            {
                controller.rb.linearVelocity = Vector3.zero;
                controller.rb.angularVelocity = Vector3.zero;
            }

            controller.transform.SetPositionAndRotation(seatPosition, seatRotation);
        }

        private void ReleaseLocalRiderIfNeeded()
        {
            if (!_localRiderLocked)
            {
                return;
            }

            _localRiderLocked = false;
            ClearCameraOverride();

            PlayerController controller = PlayerController.instance;
            if (controller != null && IsLocalRider(_rider))
            {
                Vector3 dismountPosition;
                Quaternion dismountRotation;
                if (!TryGetDismountPose(out dismountPosition, out dismountRotation))
                {
                    Quaternion yaw = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
                    dismountPosition = transform.position + yaw * new Vector3(-1.6f, 0f, -0.5f) + Vector3.up * 0.4f;
                    dismountRotation = yaw;
                }

                ReflectionHelper.SetField(controller, "kinematicTimer", 0f);
                ReflectionHelper.SetField(controller, "InputDisableTimer", 0f);
                ReflectionHelper.SetField(controller, "overrideDisableTurnTimer", 0f);

                if (controller.playerAvatarScript != null)
                {
                    ReflectionHelper.SetField(controller.playerAvatarScript, "rotationDisabled", false);
                }

                Rigidbody playerBody = controller.rb;
                if (playerBody != null)
                {
                    playerBody.isKinematic = false;
                    playerBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                    playerBody.linearVelocity = Vector3.zero;
                    playerBody.angularVelocity = Vector3.zero;
                }

                if (controller.col != null)
                {
                    controller.col.enabled = true;
                }

                controller.transform.SetPositionAndRotation(dismountPosition, dismountRotation);

                if (_localTumble != null && _rider != null && ReflectionHelper.GetField<bool>(_rider, "isTumbling"))
                {
                    if (SemiFunc.IsMasterClientOrSingleplayer())
                    {
                        _localTumble.TumbleSet(false, false, true);
                    }
                    else
                    {
                        _localTumble.TumbleRequest(false, false);
                    }
                }
            }

            _localTumble = null;
        }

        private Vector3 GetCurrentCameraPosition(PlayerController controller)
        {
            Camera mainCamera = Camera.main;
            if (mainCamera != null)
            {
                return mainCamera.transform.position;
            }

            if (controller.cameraGameObject != null)
            {
                return controller.cameraGameObject.transform.position;
            }

            return controller.transform.position + Vector3.up * 1.5f;
        }

        private bool TryGetDismountPose(out Vector3 position, out Quaternion rotation)
        {
            Transform root = _body != null ? _body.transform : transform;
            Vector3 basePosition = root.position;
            rotation = Quaternion.Euler(0f, root.eulerAngles.y, 0f);

            Vector3[] offsets =
            {
                new Vector3(-1.7f, 0f, -0.2f),
                new Vector3(1.7f, 0f, -0.2f),
                new Vector3(0f, 0f, -1.9f),
                new Vector3(0f, 0f, 1.9f)
            };

            for (int i = 0; i < offsets.Length; i++)
            {
                Vector3 candidate = basePosition + rotation * offsets[i];
                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2.5f, NavMesh.AllAreas) && Mathf.Abs(hit.position.y - basePosition.y) <= 2.5f)
                {
                    position = hit.position + Vector3.up * 0.08f;
                    return true;
                }
            }

            position = Vector3.zero;
            return false;
        }

        private void ApplyIntroCamera()
        {
            if (CameraPosition.instance == null)
            {
                return;
            }

            if (!_cameraOverrideActive)
            {
                _cameraOverrideActive = true;
                _introBlend = 0f;
                _introStartCameraPosition = _initialCameraPosition;
            }

            _introBlend += Time.deltaTime;
            Vector3 focus = GetCameraFocusPoint();
            Vector3 desiredPosition = ComputeIntroCameraPosition(focus);
            float blend = Mathf.Clamp01(_introBlend / 0.35f);
            blend = blend * blend * (3f - 2f * blend);
            Vector3 cameraPosition = Vector3.Lerp(_introStartCameraPosition, desiredPosition, blend);

            CameraPosition.instance.OverridePosition(cameraPosition, 0.2f);
            CameraPosition.instance.transform.position = cameraPosition;

            if (CameraAim.Instance != null)
            {
                CameraAim.Instance.AimTargetSet(focus, 0.25f, 20f, _tricycle.gameObject, 0);
            }
        }

        private Vector3 GetCameraFocusPoint()
        {
            if (_enemy != null && _enemy.CenterTransform != null)
            {
                return _enemy.CenterTransform.position + Vector3.up * 0.3f;
            }

            Transform bodyTransform = _tricycle != null && _tricycle.visuals != null ? _tricycle.visuals.bodyTransform : null;
            if (bodyTransform != null)
            {
                return bodyTransform.position + Vector3.up * 0.3f;
            }

            return transform.position + Vector3.up * 1.1f;
        }

        private Vector3 ComputeIntroCameraPosition(Vector3 focus)
        {
            Quaternion yaw = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            Vector3[] offsets =
            {
                new Vector3(1.2f, 0.4f, 2.25f),
                new Vector3(-1.2f, 0.4f, 2.25f),
                new Vector3(0.15f, 0.5f, 2.65f)
            };

            float bestDistance = -1f;
            Vector3 bestDirection = yaw * Vector3.forward;

            for (int i = 0; i < offsets.Length; i++)
            {
                Vector3 offset = yaw * offsets[i];
                float wantedDistance = offset.magnitude;
                if (wantedDistance < 0.01f)
                {
                    continue;
                }

                Vector3 direction = offset / wantedDistance;
                float clearDistance = GetCameraClearDistance(focus, direction, wantedDistance);
                float usableDistance = Mathf.Max(0.7f, Mathf.Min(wantedDistance, clearDistance - 0.15f));

                if (usableDistance > bestDistance)
                {
                    bestDistance = usableDistance;
                    bestDirection = direction;
                    if (usableDistance >= wantedDistance - 0.01f)
                    {
                        break;
                    }
                }
            }

            Vector3 result = focus + bestDirection * Mathf.Max(0.7f, bestDistance);
            if (result.y < focus.y - 0.35f)
            {
                result.y = focus.y - 0.35f;
            }

            return result;
        }

        private float GetCameraClearDistance(Vector3 origin, Vector3 direction, float maxDistance)
        {
            RaycastHit[] hits = Physics.SphereCastAll(origin, 0.2f, direction, maxDistance, LayerMask.GetMask("Default"), QueryTriggerInteraction.Ignore);
            float nearest = maxDistance;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider collider = hits[i].collider;
                if (collider == null || collider.GetComponentInParent<EnemyTricycle>() == _tricycle)
                {
                    continue;
                }

                if (hits[i].distance > 0.01f && hits[i].distance < nearest)
                {
                    nearest = hits[i].distance;
                }
            }

            return nearest;
        }

        private void ClearCameraOverride()
        {
            if (_cameraOverrideActive && CameraPosition.instance != null)
            {
                CameraPosition.instance.OverridePosition(Vector3.zero, 0f);
            }

            _cameraOverrideActive = false;
        }

        private void EnsureSeatOnMaster()
        {
            if (_seatReady)
            {
                return;
            }

            Transform root = _body != null ? _body.transform : transform;
            Bounds localBounds;
            if (!TryGetLocalRendererBounds(root, out localBounds))
            {
                localBounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(0.8f, 1f, 1.6f));
            }

            float width = Mathf.Max(0.4f, localBounds.size.x);
            float height = Mathf.Max(0.3f, localBounds.size.y);
            float length = Mathf.Max(0.6f, localBounds.size.z);

            float stepWidth = Mathf.Clamp(width * 0.62f, 0.5f, 0.85f);
            float stepDepth = Mathf.Clamp(length * 0.26f, 0.36f, 0.55f);
            float rearMargin = Mathf.Clamp(length * 0.04f, 0.04f, 0.1f);
            float rearZ = localBounds.min.z + rearMargin + stepDepth * 0.5f;
            float centerX = localBounds.center.x;
            float deckY = localBounds.min.y + height * 0.28f;

            float? detectedDeckY = DetectDeckHeight(root, localBounds, centerX, rearZ);
            if (detectedDeckY.HasValue)
            {
                deckY = detectedDeckY.Value;
            }

            Vector3 baseSeat = new Vector3(centerX, deckY + 0.045f, rearZ);
            _seatLocal = baseSeat + new Vector3(
                BellasTourPlugin.Settings.SeatOffsetX.Value,
                BellasTourPlugin.Settings.SeatOffsetY.Value,
                BellasTourPlugin.Settings.SeatOffsetZ.Value);
            _stepWidth = BellasTourPlugin.Settings.AddRearStep.Value ? stepWidth : 0f;
            _stepDepth = BellasTourPlugin.Settings.AddRearStep.Value ? stepDepth : 0f;
            _seatReady = true;

            if (_stepWidth > 0f && _stepDepth > 0f && _rearStep == null)
            {
                CreateRearStep(root, _seatLocal.x, _seatLocal.y - 0.045f, _seatLocal.z, _stepWidth, _stepDepth);
            }
        }

        private void ApplySeat(Vector3 seatLocal, float stepWidth, float stepDepth)
        {
            if (_seatReady)
            {
                return;
            }

            _seatLocal = seatLocal;
            _stepWidth = stepWidth;
            _stepDepth = stepDepth;
            _seatReady = true;

            if (_stepWidth > 0f && _stepDepth > 0f && _rearStep == null)
            {
                Transform root = _body != null ? _body.transform : transform;
                CreateRearStep(root, _seatLocal.x, _seatLocal.y - 0.045f, _seatLocal.z, _stepWidth, _stepDepth);
            }
        }

        private float? DetectDeckHeight(Transform root, Bounds localBounds, float x, float z)
        {
            Vector3 origin = root.TransformPoint(new Vector3(x, localBounds.max.y + 1f, z));
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, localBounds.size.y + 2.5f, ~0, QueryTriggerInteraction.Ignore);
            float? best = null;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider collider = hits[i].collider;
                if (collider == null || collider.GetComponentInParent<EnemyTricycle>() != _tricycle)
                {
                    continue;
                }

                Vector3 localPoint = root.InverseTransformPoint(hits[i].point);
                if (localPoint.y < localBounds.min.y - 0.05f || localPoint.y > localBounds.min.y + localBounds.size.y * 0.78f)
                {
                    continue;
                }

                if (!best.HasValue || localPoint.y > best.Value)
                {
                    best = localPoint.y;
                }
            }

            return best;
        }

        private bool TryGetLocalRendererBounds(Transform root, out Bounds bounds)
        {
            bounds = new Bounds();
            bool hasBounds = false;
            Renderer[] renderers = GetComponentsInChildren<Renderer>(false);

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer)
                {
                    continue;
                }

                if (_rearStep != null && renderer.gameObject == _rearStep)
                {
                    continue;
                }

                Bounds worldBounds = renderer.bounds;
                if (worldBounds.size.sqrMagnitude <= 0.0001f)
                {
                    continue;
                }

                Vector3 center = worldBounds.center;
                Vector3 extents = worldBounds.extents;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 worldCorner = center + new Vector3(
                        (corner & 1) == 0 ? -extents.x : extents.x,
                        (corner & 2) == 0 ? -extents.y : extents.y,
                        (corner & 4) == 0 ? -extents.z : extents.z);
                    Vector3 localCorner = root.InverseTransformPoint(worldCorner);

                    if (!hasBounds)
                    {
                        bounds = new Bounds(localCorner, Vector3.zero);
                        hasBounds = true;
                    }
                    else
                    {
                        bounds.Encapsulate(localCorner);
                    }
                }
            }

            return hasBounds;
        }

        private void CreateRearStep(Transform root, float x, float topY, float z, float width, float depth)
        {
            GameObject step = GameObject.CreatePrimitive(PrimitiveType.Cube);
            step.name = "BellaTour RearStep";

            Collider stepCollider = step.GetComponent<Collider>();
            if (stepCollider != null)
            {
                stepCollider.enabled = false;
                Destroy(stepCollider);
            }

            step.transform.SetParent(root, false);
            step.transform.localPosition = new Vector3(x, topY - 0.025f, z);
            step.transform.localRotation = Quaternion.identity;
            step.transform.localScale = new Vector3(width, 0.05f, depth);

            Renderer stepRenderer = step.GetComponent<Renderer>();
            if (stepRenderer != null)
            {
                Material template = FindTricycleMaterial(root);
                Material material = template != null ? new Material(template) : null;
                if (material == null)
                {
                    Shader shader = Shader.Find("Sprites/Default");
                    if (shader == null)
                    {
                        shader = Shader.Find("Standard");
                    }

                    if (shader != null)
                    {
                        material = new Material(shader);
                    }
                }

                if (material != null)
                {
                    Color color = new Color(0.17f, 0.18f, 0.2f, 1f);
                    material.mainTexture = null;
                    material.color = color;
                    if (material.HasProperty("_BaseColor"))
                    {
                        material.SetColor("_BaseColor", color);
                    }

                    if (material.HasProperty("_Metallic"))
                    {
                        material.SetFloat("_Metallic", 0.45f);
                    }

                    if (material.HasProperty("_Smoothness"))
                    {
                        material.SetFloat("_Smoothness", 0.45f);
                    }

                    stepRenderer.material = material;
                }
            }

            _rearStep = step;
        }

        private Material FindTricycleMaterial(Transform root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(false);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer)
                {
                    continue;
                }

                if (_rearStep != null && renderer.gameObject == _rearStep)
                {
                    continue;
                }

                Material material = renderer.sharedMaterial;
                if (material != null && material.shader != null)
                {
                    return material;
                }
            }

            return null;
        }

        private Vector3 GetSeatWorldPosition(out Quaternion rotation)
        {
            Transform root = _body != null ? _body.transform : transform;
            rotation = root.rotation;
            return root.TransformPoint(_seatLocal);
        }

        private List<Vector3> BuildTourRouteOnMaster()
        {
            List<Vector3> route = new List<Vector3>();
            if (_navAgent == null)
            {
                return route;
            }

            int areaMask = _navAgent.areaMask;
            Vector3 basePosition = _body != null ? _body.position : transform.position;
            Vector3 origin;
            if (!NavMesh.SamplePosition(basePosition, out NavMeshHit originHit, 4f, areaMask))
            {
                if (!_navAgent.enabled || !_navAgent.isOnNavMesh)
                {
                    return route;
                }

                origin = _navAgent.nextPosition;
            }
            else
            {
                origin = originHit.position;
            }

            List<Vector3> candidates = new List<Vector3>();
            List<LevelPoint> levelPoints = SemiFunc.LevelPointsGetAll();
            if (levelPoints != null)
            {
                NavMeshPath testPath = new NavMeshPath();
                for (int i = 0; i < levelPoints.Count; i++)
                {
                    LevelPoint point = levelPoints[i];
                    if (point == null)
                    {
                        continue;
                    }

                    if (!NavMesh.SamplePosition(point.transform.position, out NavMeshHit hit, 2.5f, areaMask))
                    {
                        continue;
                    }

                    if (IsReachable(origin, hit.position, areaMask, testPath))
                    {
                        candidates.Add(hit.position);
                    }
                }
            }

            if (candidates.Count < 3)
            {
                AddRadialCandidates(origin, areaMask, candidates);
            }

            List<Vector3> spreadStops = SelectSpreadStops(origin, candidates);
            route = OrderStops(origin, spreadStops);
            if (route.Count > 0)
            {
                route.Add(origin);
            }

            return route;
        }

        private static bool IsReachable(Vector3 from, Vector3 to, int areaMask, NavMeshPath path)
        {
            if (HorizontalDistance(from, to) < 0.5f)
            {
                return false;
            }

            if (!NavMesh.CalculatePath(from, to, areaMask, path))
            {
                return false;
            }

            return path.status == NavMeshPathStatus.PathComplete && path.corners.Length > 1;
        }

        private static void AddRadialCandidates(Vector3 origin, int areaMask, List<Vector3> candidates)
        {
            float[] radii = { 8f, 16f, 26f };
            NavMeshPath path = new NavMeshPath();
            for (int r = 0; r < radii.Length; r++)
            {
                for (int step = 0; step < 12; step++)
                {
                    float angle = step * 30f * Mathf.Deg2Rad;
                    Vector3 target = origin + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radii[r];
                    if (!NavMesh.SamplePosition(target, out NavMeshHit hit, 3f, areaMask))
                    {
                        continue;
                    }

                    if (IsReachable(origin, hit.position, areaMask, path))
                    {
                        candidates.Add(hit.position);
                    }
                }
            }
        }

        private List<Vector3> SelectSpreadStops(Vector3 origin, List<Vector3> candidates)
        {
            List<Vector3> selected = new List<Vector3>();
            List<Vector3> pool = new List<Vector3>();
            for (int i = 0; i < candidates.Count; i++)
            {
                if (HorizontalDistance(candidates[i], origin) > 1.3f)
                {
                    pool.Add(candidates[i]);
                }
            }

            int maxStops = Mathf.Clamp(BellasTourPlugin.Settings.MaxStops.Value, 1, 64);
            float spacing = Mathf.Max(1.5f, BellasTourPlugin.Settings.MinStopSpacing.Value);
            List<Vector3> anchors = new List<Vector3> { origin };

            while (selected.Count < maxStops && pool.Count > 0)
            {
                int bestIndex = -1;
                float bestScore = -1f;
                float bestMinimumDistance = 0f;

                for (int i = 0; i < pool.Count; i++)
                {
                    float minimumDistance = float.MaxValue;
                    for (int a = 0; a < anchors.Count; a++)
                    {
                        minimumDistance = Mathf.Min(minimumDistance, HorizontalDistance(pool[i], anchors[a]));
                    }

                    if (minimumDistance > bestScore)
                    {
                        bestScore = minimumDistance;
                        bestMinimumDistance = minimumDistance;
                        bestIndex = i;
                    }
                }

                if (bestIndex < 0)
                {
                    break;
                }

                if (selected.Count > 0 && bestMinimumDistance < spacing)
                {
                    break;
                }

                Vector3 chosen = pool[bestIndex];
                pool.RemoveAt(bestIndex);
                selected.Add(chosen);
                anchors.Add(chosen);
            }

            return selected;
        }

        private static List<Vector3> OrderStops(Vector3 origin, List<Vector3> stops)
        {
            List<Vector3> ordered = new List<Vector3>();
            List<Vector3> remaining = new List<Vector3>(stops);
            Vector3 current = origin;

            while (remaining.Count > 0)
            {
                int nearestIndex = 0;
                float nearestDistance = float.MaxValue;
                for (int i = 0; i < remaining.Count; i++)
                {
                    float distance = HorizontalDistance(remaining[i], current);
                    if (distance < nearestDistance)
                    {
                        nearestDistance = distance;
                        nearestIndex = i;
                    }
                }

                current = remaining[nearestIndex];
                remaining.RemoveAt(nearestIndex);
                ordered.Add(current);
            }

            return ordered;
        }

        private void DriveTourOnMaster()
        {
            if (_navAgentManager == null || _navAgent == null || _route == null || _routeIndex >= _route.Count)
            {
                EndTour(true);
                return;
            }

            Vector3 position = _body != null ? _body.position : transform.position;
            Vector3 target = _route[_routeIndex];
            float speed = BellasTourPlugin.Settings.TourSpeed.Value;
            float arrivalRadius = BellasTourPlugin.Settings.ArrivalRadius.Value;

            if (HorizontalDistance(position, target) <= arrivalRadius && Mathf.Abs(position.y - target.y) <= 2.2f)
            {
                AdvanceStop();
                return;
            }

            if (_navAgent.enabled && _navAgent.isOnNavMesh)
            {
                if (_navAgent.speed != speed)
                {
                    _navAgent.speed = speed;
                }

                float acceleration = Mathf.Max(4f, speed * 1.8f);
                if (_navAgent.acceleration != acceleration)
                {
                    _navAgent.acceleration = acceleration;
                }

                if (!_navAgent.pathPending && _navAgent.hasPath && _navAgent.remainingDistance <= Mathf.Max(arrivalRadius, _navAgent.stoppingDistance + 0.2f))
                {
                    AdvanceStop();
                    return;
                }

                _navAgentManager.SetDestination(target);
            }
            else
            {
                if (NavMesh.SamplePosition(position, out NavMeshHit hit, 4f, _navAgent.areaMask))
                {
                    _navAgentManager.Warp(hit.position, true);
                    _navAgentManager.SetDestination(target);
                }
                else
                {
                    EndTour(false);
                }

                return;
            }

            if (_enemyBody != null)
            {
                _enemyBody.OverrideFollowPosition(0.2f, Mathf.Max(5f, speed + 2.5f), 30f);
            }

            if (_tricycle.followTargetTransform != null)
            {
                Vector3 direction = _navAgent.velocity;
                direction.y = 0f;
                if (direction.sqrMagnitude < 0.04f)
                {
                    direction = target - position;
                    direction.y = 0f;
                }

                if (direction.sqrMagnitude > 0.001f)
                {
                    Quaternion targetRotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
                    _tricycle.followTargetTransform.rotation = Quaternion.RotateTowards(
                        _tricycle.followTargetTransform.rotation,
                        targetRotation,
                        240f * Time.deltaTime);
                }
            }

            _stuckCheckTimer += Time.deltaTime;
            if (_stuckCheckTimer < 2.2f)
            {
                return;
            }

            _stuckCheckTimer = 0f;
            float moved = HorizontalDistance(position, _lastStuckPosition);
            _lastStuckPosition = position;
            if (moved >= 0.35f)
            {
                _stuckAttempts = 0;
                return;
            }

            _stuckAttempts++;
            if (_stuckAttempts == 1)
            {
                _navAgentManager.ResetPath();
                _navAgentManager.SetDestination(target);
            }
            else if (_stuckAttempts == 2)
            {
                Vector3 nudgeTarget = _navAgent.steeringTarget;
                Vector3 delta = nudgeTarget - position;
                if (delta.sqrMagnitude < 0.04f)
                {
                    delta = target - position;
                }

                Vector3 warpTarget = position + Vector3.ClampMagnitude(delta, 3f);
                if (NavMesh.SamplePosition(warpTarget, out NavMeshHit hit, 2.5f, _navAgent.areaMask))
                {
                    _navAgentManager.Warp(hit.position, true);
                }

                _navAgentManager.SetDestination(target);
            }
            else
            {
                _stuckAttempts = 0;
                AdvanceStop();
            }
        }

        private void AdvanceStop()
        {
            _routeIndex++;
            _stuckCheckTimer = 0f;
            _stuckAttempts = 0;
            _lastStuckPosition = _body != null ? _body.position : transform.position;

            if (_route == null || _routeIndex >= _route.Count)
            {
                EndTour(true);
                return;
            }

            if (_navAgentManager != null)
            {
                _navAgentManager.SetDestination(_route[_routeIndex]);
            }
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private void EnsureVoiceObjects()
        {
            if (_voiceOutput == null)
            {
                _voiceOutput = gameObject.AddComponent<AudioSource>();
                _voiceOutput.playOnAwake = false;
                _voiceOutput.spatialBlend = 1f;
                _voiceOutput.dopplerLevel = 0f;
                _voiceOutput.minDistance = 3f;
                _voiceOutput.maxDistance = 35f;
                _voiceOutput.rolloffMode = AudioRolloffMode.Linear;
                _voiceOutput.volume = 1f;
                _voiceOutput.priority = 64;
            }

            int frequency = BellasTourPlugin.Settings.VoiceBaseFrequency.Value;
            if (_speech == null)
            {
                _speechObject = new GameObject("BellaTourSpeech");
                _speechObject.transform.SetParent(transform, false);
                _speechObject.SetActive(false);
                _speechObject.AddComponent<AudioSource>();
                _speech = _speechObject.AddComponent<Speech>();
                _speech.useStreamingMode = false;
                _speech.maxAutoCachedClips = 8;
                _speech.voiceBaseFrequency = frequency;
                _speech.voicingSource = SpeechSynth.VoicingSource.natural;
                _speech.msPerSpeechFrame = 10;
                _speech.flutter = 10;
                _speech.flutterSpeed = 1f;
                _speechObject.SetActive(true);
            }
            else if (_speech.voiceBaseFrequency != frequency)
            {
                _speech.voiceBaseFrequency = frequency;
                _clipCache.Clear();
            }
        }

        private AudioClip GetOrCreateClip(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return null;
            }

            string key = BellasTourPlugin.Settings.VoiceBaseFrequency.Value + "|" + line;
            if (_clipCache.TryGetValue(key, out AudioClip cached) && cached != null)
            {
                return cached;
            }

            try
            {
                EnsureVoiceObjects();
                _speech.pregenerate(out SpeechClip generated, line, false, true);
                AudioClip clip = generated != null ? generated.pregenAudio : null;
                if (clip != null)
                {
                    _clipCache[key] = clip;
                }

                return clip;
            }
            catch (Exception exception)
            {
                BellasTourPlugin.Log.LogWarning("Could not synthesize Bella's voice line: " + exception.Message);
                return null;
            }
        }

        private void PlayVoiceLine(string line, out float clipLength)
        {
            clipLength = 0f;
            AudioClip clip = GetOrCreateClip(line);
            if (clip == null)
            {
                return;
            }

            EnsureVoiceObjects();
            clipLength = clip.length;
            _voiceOutput.Stop();
            _voiceOutput.clip = clip;
            _voiceOutput.Play();
        }

        private void ShowSubtitle(string line, float seconds)
        {
            if (!BellasTourPlugin.Settings.ShowSubtitles.Value || string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            if (_subtitleText == null)
            {
                CreateSubtitleUi();
            }

            if (_subtitleText == null)
            {
                return;
            }

            _subtitleText.text = line;
            _subtitleObject.SetActive(true);
            _subtitleHideAt = Time.time + Mathf.Max(0.5f, seconds);
        }

        private void UpdateSubtitle()
        {
            if (_subtitleObject == null || _subtitleText == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(_subtitleText.text) && Time.time >= _subtitleHideAt)
            {
                _subtitleText.text = string.Empty;
            }
        }

        private void CreateSubtitleUi()
        {
            GameObject hud = GameObject.Find("Game Hud");
            if (hud == null)
            {
                return;
            }

            TMP_Text fontSource = null;
            GameObject taxHaul = GameObject.Find("Tax Haul");
            if (taxHaul != null)
            {
                fontSource = taxHaul.GetComponent<TMP_Text>();
            }

            if (fontSource == null)
            {
                fontSource = hud.GetComponentInChildren<TMP_Text>(true);
            }

            if (fontSource == null || fontSource.font == null)
            {
                return;
            }

            _subtitleObject = new GameObject("BellaTour Subtitle", typeof(RectTransform));
            _subtitleObject.transform.SetParent(hud.transform, false);
            _subtitleText = _subtitleObject.AddComponent<TextMeshProUGUI>();
            _subtitleText.font = fontSource.font;
            _subtitleText.fontSize = 30f;
            _subtitleText.fontStyle = FontStyles.Bold;
            _subtitleText.color = new Color(1f, 0.93f, 0.97f, 1f);
            _subtitleText.alignment = TextAlignmentOptions.Center;
            _subtitleText.enableWordWrapping = true;
            _subtitleText.raycastTarget = false;
            _subtitleText.outlineWidth = 0.2f;
            _subtitleText.outlineColor = new Color32(0, 0, 0, 255);
            _subtitleText.text = string.Empty;

            RectTransform rect = _subtitleObject.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, 165f);
            rect.sizeDelta = new Vector2(1200f, 100f);
            _subtitleObject.SetActive(false);
        }

        private void StopVoiceAndSubtitle()
        {
            if (_voiceOutput != null)
            {
                _voiceOutput.Stop();
            }

            if (_subtitleText != null)
            {
                _subtitleText.text = string.Empty;
            }
        }
    }
}
