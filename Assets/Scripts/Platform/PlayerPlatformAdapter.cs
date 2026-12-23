// PlayerPlatformAdapter.cs
// One adapter for the player's avatar and voice. Game code calls this script,
// not the Meta SDKs, so we can test or swap a backend in one place.
//
// Flat-screen test in a desktop build:
//   1. Put this script on an empty GameObject on the ground (y = 0) in a scene
//      with a camera and a light.
//   2. Install Meta Avatars SDK 40.0.1. Add the AvatarSdkManagerStyle2Meta prefab
//      from the SDK samples to the scene. This is the Meta Avatars SDK Manager.
//      Get a PC app id from the Meta developer dashboard. Paste it into
//      Meta Pc App Id on this script, or set it in Meta > Platform > Edit
//      Settings (the "Oculus Rift" field).
//   3. Add META_AVATARS_SDK to Project Settings > Player > Scripting Define Symbols.
//   4. Sign in to the Meta or Oculus desktop app on this PC. Build a Windows
//      desktop player and run it.
//      - "Avatar: Meta avatar loaded" means the Meta avatar worked.
//      - "Avatar: capsule fallback" shows the blue capsule and the reason.
//   5. Remove META_AVATARS_SDK (or untick Try Meta Avatar) and rebuild to test
//      the fallback path.
//
// The Meta avatar is drawn in third person, full body, with no VR input. That
// makes it visible in a flat-screen build. VR input comes later.

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
#if META_AVATARS_SDK
using System.Threading.Tasks;
using Oculus.Avatar2;
using Oculus.Platform;
using CAPI = Oculus.Avatar2.CAPI;
#endif

[DisallowMultipleComponent]
public class PlayerPlatformAdapter : MonoBehaviour
{
    public enum AvatarState
    {
        Loading,
        MetaAvatarLoaded,
        CapsuleFallback,
        None
    }

    public enum VoiceState
    {
        Off,
        Ready,
        Unavailable
    }

    // A voice backend joins a channel, leaves it, and takes mute and push-to-talk.
    // The adapter calls only this interface. No voice SDK is connected yet.
    public interface IVoiceBackend
    {
        bool IsAvailable { get; }
        void Join(string channelName, bool spatial, bool pushToTalk);
        void Leave();
        void SetMuted(bool muted);
        void SetPushToTalk(bool held);
    }

    [Header("Avatar test")]
    [Tooltip("Try to load the logged-in Meta avatar. If this is off, use the capsule fallback.")]
    [SerializeField] private bool tryMetaAvatar = true;
    [Tooltip("Optional PC app id from the Meta developer dashboard. Leave empty to use Meta > Platform > Edit Settings.")]
    [SerializeField] private string metaPcAppId = string.Empty;
    [Tooltip("Show a blue capsule while loading and when Meta avatar loading fails.")]
    [SerializeField] private bool useCapsuleFallback = true;
    [Tooltip("Seconds to wait for the Meta platform, token and avatar download together.")]
    [SerializeField, Min(1f)] private float metaAvatarLoadTimeoutSeconds = 30f;
    [Tooltip("Optional. The avatar visual goes under this transform. If empty, this transform is used.")]
    [SerializeField] private Transform avatarAnchor;
    [SerializeField] private Color capsuleColor = new Color(0.15f, 0.45f, 0.95f, 1f);
    [SerializeField, Min(0.1f)] private float capsuleRadius = 0.35f;
    [SerializeField, Min(0.5f)] private float capsuleHeight = 1.8f;
    [Tooltip("Show the avatar test result on screen. Turn this off for normal play.")]
    [SerializeField] private bool showStatusOverlay = true;

    [Header("Voice (no backend connected yet)")]
    [Tooltip("Push-to-talk is the default for raids. A later voice backend reads this value.")]
    [SerializeField] private bool pushToTalkDefault = true;

    public AvatarState CurrentAvatarState { get; private set; } = AvatarState.Loading;
    public string AvatarMessage { get; private set; } = "Loading the avatar.";
    public event Action<AvatarState, string> AvatarStateChanged;

    public VoiceState CurrentVoiceState { get; private set; } = VoiceState.Off;
    public bool VoiceMuted { get; private set; }
    public bool VoicePushToTalkHeld { get; private set; }
    public bool VoicePushToTalkDefault => pushToTalkDefault;
    public event Action<VoiceState> VoiceStateChanged;
    public event Action<bool> VoiceMuteChanged;
    public event Action<bool> VoicePushToTalkChanged;

    private readonly List<Material> _ownedMaterials = new List<Material>();
    private Transform _anchor;
    private GameObject _capsuleVisual;
    private IVoiceBackend _voiceBackend;
    private GUIStyle _overlayStyle;

#if META_AVATARS_SDK
    private FlatScreenMetaAvatarEntity _metaEntity;
    private bool _metaAvatarLoadedThisAttempt;
#endif

    private void Awake()
    {
        _anchor = avatarAnchor != null ? avatarAnchor : transform;
        if (useCapsuleFallback)
        {
            BuildCapsuleFallback();
        }
    }

    private void Start()
    {
        if (!tryMetaAvatar)
        {
            UseCapsuleFallback("Meta avatar is off in the settings.");
            return;
        }

#if META_AVATARS_SDK
        StartCoroutine(LoadMetaAvatarRoutine());
#else
        UseCapsuleFallback("This build has no Meta Avatars SDK code. Add the scripting define META_AVATARS_SDK and rebuild.");
#endif
    }

    private void OnDestroy()
    {
#if META_AVATARS_SDK
        DestroyMetaEntity();
#endif
        if (_voiceBackend != null)
        {
            _voiceBackend.Leave();
            _voiceBackend = null;
        }
        if (_capsuleVisual != null)
        {
            Destroy(_capsuleVisual);
        }
        for (int i = 0; i < _ownedMaterials.Count; i++)
        {
            if (_ownedMaterials[i] != null)
            {
                Destroy(_ownedMaterials[i]);
            }
        }
        _ownedMaterials.Clear();
    }

    private void OnGUI()
    {
        if (!showStatusOverlay)
        {
            return;
        }

        string line;
        switch (CurrentAvatarState)
        {
            case AvatarState.MetaAvatarLoaded:
                line = "Avatar: Meta avatar loaded. Capsule fallback is hidden.";
                break;
            case AvatarState.CapsuleFallback:
                line = "Avatar: capsule fallback. " + AvatarMessage;
                break;
            case AvatarState.None:
                line = "Avatar: no visual. " + AvatarMessage;
                break;
            default:
                line = "Avatar: loading. " + AvatarMessage;
                break;
        }

        if (_overlayStyle == null)
        {
            _overlayStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
        }
        GUI.Box(new Rect(12f, 12f, 620f, 62f), GUIContent.none);
        GUI.Label(new Rect(22f, 20f, 600f, 46f), line, _overlayStyle);
    }

    // ---------- Avatar fallback ----------

    private void UseCapsuleFallback(string reason)
    {
        if (useCapsuleFallback && _capsuleVisual != null)
        {
            _capsuleVisual.SetActive(true);
            SetAvatarState(AvatarState.CapsuleFallback, reason);
        }
        else
        {
            SetAvatarState(AvatarState.None, reason);
        }
        Debug.LogWarning("[avatar] Capsule fallback. " + reason, this);
    }

    private void ShowMetaAvatar()
    {
        if (_capsuleVisual != null)
        {
            _capsuleVisual.SetActive(false);
        }
        SetAvatarState(AvatarState.MetaAvatarLoaded, "Meta avatar loaded.");
        Debug.Log("[avatar] Meta avatar loaded. Capsule fallback is hidden.", this);
    }

    private void SetAvatarState(AvatarState state, string message)
    {
        CurrentAvatarState = state;
        AvatarMessage = message ?? string.Empty;
        AvatarStateChanged?.Invoke(CurrentAvatarState, AvatarMessage);
    }

    private void BuildCapsuleFallback()
    {
        if (_capsuleVisual != null)
        {
            return;
        }

        _capsuleVisual = new GameObject("Avatar fallback (capsule)");
        _capsuleVisual.transform.SetParent(_anchor, false);
        _capsuleVisual.transform.localPosition = Vector3.zero;
        _capsuleVisual.transform.localRotation = Quaternion.identity;
        _capsuleVisual.transform.localScale = Vector3.one;

        Material bodyMaterial = CreateColorMaterial(capsuleColor, "Avatar fallback blue");
        Material markerMaterial = CreateColorMaterial(new Color(0.92f, 0.96f, 1f, 1f), "Avatar fallback marker");

        // The built-in capsule is 2 units tall and 1 unit wide.
        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        body.name = "Body";
        RemoveCollider(body);
        body.transform.SetParent(_capsuleVisual.transform, false);
        body.transform.localPosition = new Vector3(0f, capsuleHeight * 0.5f, 0f);
        body.transform.localRotation = Quaternion.identity;
        body.transform.localScale = new Vector3(capsuleRadius * 2f, capsuleHeight * 0.5f, capsuleRadius * 2f);
        SetMaterial(body, bodyMaterial);

        // The marker shows the front of the player on a flat screen.
        GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
        marker.name = "Front marker";
        RemoveCollider(marker);
        marker.transform.SetParent(_capsuleVisual.transform, false);
        marker.transform.localPosition = new Vector3(0f, capsuleHeight * 0.84f, capsuleRadius * 0.92f);
        marker.transform.localRotation = Quaternion.identity;
        marker.transform.localScale = new Vector3(capsuleRadius * 0.7f, capsuleRadius * 0.35f, capsuleRadius * 0.3f);
        SetMaterial(marker, markerMaterial);
    }

    private static void RemoveCollider(GameObject target)
    {
        Collider collider = target.GetComponent<Collider>();
        if (collider != null)
        {
            collider.enabled = false;
            Destroy(collider);
        }
    }

    private static void SetMaterial(GameObject target, Material material)
    {
        if (material == null)
        {
            return;
        }
        Renderer renderer = target.GetComponent<Renderer>();
        if (renderer != null)
        {
            renderer.sharedMaterial = material;
        }
    }

    private Material CreateColorMaterial(Color color, string materialName)
    {
        // Pick a shader that works in the built-in pipeline and in URP.
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }
        if (shader == null)
        {
            shader = Shader.Find("Universal Render Pipeline/Unlit");
        }
        if (shader == null)
        {
            shader = Shader.Find("Unlit/Color");
        }
        if (shader == null)
        {
            Debug.LogWarning("[avatar] No usable color shader was found. The capsule uses the default material.", this);
            return null;
        }

        Material material = new Material(shader) { name = materialName };
        if (material.HasProperty("_BaseColor"))
        {
            material.SetColor("_BaseColor", color);
        }
        if (material.HasProperty("_Color"))
        {
            material.SetColor("_Color", color);
        }
        _ownedMaterials.Add(material);
        return material;
    }

    // ---------- Meta avatar (desktop test) ----------
#if META_AVATARS_SDK
    private IEnumerator LoadMetaAvatarRoutine()
    {
        _metaAvatarLoadedThisAttempt = false;
        float deadline = Time.unscaledTime + Mathf.Max(1f, metaAvatarLoadTimeoutSeconds);

        if (FindFirstObjectByType<OvrAvatarManager>() == null)
        {
            UseCapsuleFallback("No OvrAvatarManager is in the scene. Add the AvatarSdkManagerStyle2Meta prefab from the Meta Avatars SDK samples.");
            yield break;
        }

        // 1. Start the Meta platform.
        if (!Core.IsInitialized())
        {
            bool initDone = false;
            string initError = null;
            try
            {
                string appId = string.IsNullOrWhiteSpace(metaPcAppId) ? null : metaPcAppId.Trim();
                Core.AsyncInitialize(appId).OnComplete(message =>
                {
                    if (message.IsError)
                    {
                        initError = message.GetError() != null ? message.GetError().Message : "unknown error";
                    }
                    else if (message.Data == null || message.Data.Result != PlatformInitializeResult.Success)
                    {
                        initError = message.Data != null
                            ? "platform result " + message.Data.Result
                            : "empty platform result";
                    }
                    initDone = true;
                });
            }
            catch (Exception exception)
            {
                initError = exception.Message;
                initDone = true;
            }

            while (!initDone && Time.unscaledTime < deadline)
            {
                yield return null;
            }
            if (!initDone)
            {
                UseCapsuleFallback("Meta platform initialization timed out.");
                yield break;
            }
            if (!string.IsNullOrEmpty(initError))
            {
                UseCapsuleFallback("Meta platform initialization failed: " + initError);
                yield break;
            }
        }

        // 2. Check that this Meta account can use the app.
        bool entitled = false;
        string entitlementError = null;
        bool entitlementDone = false;
        try
        {
            var entitlementRequest = Entitlements.IsUserEntitledToApplication();
            if (entitlementRequest == null)
            {
                entitlementError = "Meta did not start the entitlement check.";
                entitlementDone = true;
            }
            else
            {
                entitlementRequest.OnComplete(message =>
                {
                    if (message.IsError)
                    {
                        entitlementError = message.GetError() != null ? message.GetError().Message : "unknown error";
                    }
                    else
                    {
                        entitled = true;
                    }
                    entitlementDone = true;
                });
            }
        }
        catch (Exception exception)
        {
            entitlementError = exception.Message;
            entitlementDone = true;
        }

        while (!entitlementDone && Time.unscaledTime < deadline)
        {
            yield return null;
        }
        if (!entitlementDone)
        {
            UseCapsuleFallback("Meta entitlement check timed out.");
            yield break;
        }
        if (!entitled)
        {
            UseCapsuleFallback("Meta entitlement check failed: " +
                               (string.IsNullOrEmpty(entitlementError) ? "unknown error" : entitlementError));
            yield break;
        }

        // 3. Get an access token and give it to the avatar SDK.
        string accessToken = null;
        string tokenError = null;
        bool tokenDone = false;
        try
        {
            Users.GetAccessToken().OnComplete(message =>
            {
                if (message.IsError)
                {
                    tokenError = message.GetError() != null ? message.GetError().Message : "unknown error";
                }
                else
                {
                    accessToken = message.Data;
                }
                tokenDone = true;
            });
        }
        catch (Exception exception)
        {
            tokenError = exception.Message;
            tokenDone = true;
        }

        while (!tokenDone && Time.unscaledTime < deadline)
        {
            yield return null;
        }
        if (!tokenDone)
        {
            UseCapsuleFallback("Timed out getting the Meta access token.");
            yield break;
        }
        if (!string.IsNullOrEmpty(tokenError) || string.IsNullOrEmpty(accessToken))
        {
            UseCapsuleFallback("Could not get the Meta access token: " +
                               (string.IsNullOrEmpty(tokenError) ? "the token is empty" : tokenError));
            yield break;
        }

        try
        {
            OvrAvatarEntitlement.SetAccessToken(accessToken);
        }
        catch (Exception exception)
        {
            UseCapsuleFallback("Could not set the Meta avatar token: " + exception.Message);
            yield break;
        }

        // 4. Find the logged-in Meta user.
        ulong userId = 0;
        string userError = null;
        bool userDone = false;
        try
        {
            Users.GetLoggedInUser().OnComplete(message =>
            {
                if (message.IsError)
                {
                    userError = message.GetError() != null ? message.GetError().Message : "unknown error";
                }
                else if (message.Data != null)
                {
                    userId = message.Data.ID;
                }
                userDone = true;
            });
        }
        catch (Exception exception)
        {
            userError = exception.Message;
            userDone = true;
        }

        while (!userDone && Time.unscaledTime < deadline)
        {
            yield return null;
        }
        if (!userDone)
        {
            UseCapsuleFallback("Timed out getting the Meta user.");
            yield break;
        }
        if (!string.IsNullOrEmpty(userError))
        {
            UseCapsuleFallback("Could not get the Meta user: " + userError);
            yield break;
        }
        if (userId == 0)
        {
            UseCapsuleFallback("Meta did not return a logged-in user.");
            yield break;
        }

        // 5. Check that the user has an avatar before we create the avatar object.
        string requestError;
        Task<OvrAvatarManager.HasAvatarRequestResultCode> hasAvatarRequest = StartHasAvatarRequest(userId, out requestError);
        if (hasAvatarRequest == null)
        {
            UseCapsuleFallback("Could not ask Meta for the avatar: " + requestError);
            yield break;
        }

        while (!hasAvatarRequest.IsCompleted && Time.unscaledTime < deadline)
        {
            yield return null;
        }
        if (!hasAvatarRequest.IsCompleted)
        {
            UseCapsuleFallback("Timed out checking whether the Meta user has an avatar.");
            yield break;
        }
        if (hasAvatarRequest.IsFaulted || hasAvatarRequest.IsCanceled)
        {
            string fault = hasAvatarRequest.Exception != null
                ? hasAvatarRequest.Exception.GetBaseException().Message
                : "the request was cancelled";
            UseCapsuleFallback("The Meta avatar check failed: " + fault);
            yield break;
        }
        if (hasAvatarRequest.Result != OvrAvatarManager.HasAvatarRequestResultCode.HasAvatar)
        {
            UseCapsuleFallback("The Meta account has no usable avatar (" + hasAvatarRequest.Result + ").");
            yield break;
        }

        // 6. Create a local, third-person, full-body avatar and load it from the CDN.
        string setupError = null;
        bool setupOk = false;
        try
        {
            GameObject avatarObject = new GameObject("Meta avatar (flat screen)");
            avatarObject.transform.SetParent(_anchor, false);
            avatarObject.transform.localPosition = Vector3.zero;
            avatarObject.transform.localRotation = Quaternion.identity;
            avatarObject.transform.localScale = Vector3.one;

            _metaEntity = avatarObject.AddComponent<FlatScreenMetaAvatarEntity>();
            _metaEntity.OnUserAvatarLoadedEvent.AddListener(HandleMetaAvatarLoaded);
            _metaEntity.PrepareAndLoad(userId);
            setupOk = true;
        }
        catch (Exception exception)
        {
            setupError = exception.Message;
        }

        if (!setupOk)
        {
            FailMetaAvatar("Could not start the Meta avatar: " + setupError);
            yield break;
        }

        // 7. Wait for the loaded event. If it does not come, keep the capsule.
        while (!_metaAvatarLoadedThisAttempt && Time.unscaledTime < deadline)
        {
            if (_metaEntity == null)
            {
                FailMetaAvatar("The Meta avatar object was removed before the avatar loaded.");
                yield break;
            }
            yield return null;
        }

        if (!_metaAvatarLoadedThisAttempt)
        {
            FailMetaAvatar("The Meta avatar did not load in " + metaAvatarLoadTimeoutSeconds.ToString("0") + " seconds.");
            yield break;
        }

        ShowMetaAvatar();
    }

    private static Task<OvrAvatarManager.HasAvatarRequestResultCode> StartHasAvatarRequest(ulong userId, out string error)
    {
        error = null;
        try
        {
            return OvrAvatarManager.Instance.UserHasAvatarAsync(userId);
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return null;
        }
    }

    private void HandleMetaAvatarLoaded(OvrAvatarEntity entity)
    {
        if (entity == _metaEntity)
        {
            _metaAvatarLoadedThisAttempt = true;
        }
    }

    private void FailMetaAvatar(string reason)
    {
        DestroyMetaEntity();
        if (useCapsuleFallback && _capsuleVisual != null)
        {
            _capsuleVisual.SetActive(true);
            SetAvatarState(AvatarState.CapsuleFallback, reason);
        }
        else
        {
            SetAvatarState(AvatarState.None, reason);
        }
        Debug.LogWarning("[avatar] Meta avatar failed: " + reason +
                         (useCapsuleFallback ? " The capsule fallback stays." : string.Empty), this);
    }

    private void DestroyMetaEntity()
    {
        if (_metaEntity == null)
        {
            return;
        }
        try
        {
            _metaEntity.OnUserAvatarLoadedEvent.RemoveListener(HandleMetaAvatarLoaded);
            _metaEntity.Teardown();
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[avatar] Could not tear down the Meta avatar cleanly: " + exception.Message, this);
        }
        Destroy(_metaEntity.gameObject);
        _metaEntity = null;
    }

    // A local avatar in third person with a full body. No VR input is used, so
    // the avatar can show in a flat-screen desktop build.
    private sealed class FlatScreenMetaAvatarEntity : OvrAvatarEntity
    {
        public void PrepareAndLoad(ulong userId)
        {
            Teardown();
            SetIsLocal(true);

            // Start from the SDK defaults (all LODs, light quality), then keep
            // only the third-person full-body view.
            CAPI.ovrAvatar2EntityFilters filters = CAPI.OvrAvatar2_DefaultLoadFilters;
            filters.manifestationFlags = CAPI.ovrAvatar2EntityManifestationFlags.Full;
            filters.viewFlags = CAPI.ovrAvatar2EntityViewFlags.ThirdPerson;

            _creationInfo = new CAPI.ovrAvatar2EntityCreateInfo
            {
                features = CAPI.ovrAvatar2EntityFeatures.Preset_Default,
                renderFilters = filters
            };

            CreateEntity();
            SetActiveManifestation(CAPI.ovrAvatar2EntityManifestationFlags.Full);
            SetActiveView(CAPI.ovrAvatar2EntityViewFlags.ThirdPerson);

            _userId = userId;
            LoadUser();
        }
    }
#endif

    // ---------- Voice ----------

    // Connect a voice backend later. Game code still calls only this adapter.
    public void SetVoiceBackend(IVoiceBackend backend)
    {
        if (_voiceBackend != null)
        {
            _voiceBackend.Leave();
        }
        _voiceBackend = backend;
        if (_voiceBackend != null)
        {
            _voiceBackend.SetMuted(VoiceMuted);
        }
        SetVoiceState(VoiceState.Off);
    }

    public bool JoinVoice(string channelName, bool spatial = true, bool? pushToTalk = null)
    {
        VoicePushToTalkHeld = false;
        if (_voiceBackend == null || !_voiceBackend.IsAvailable)
        {
            SetVoiceState(VoiceState.Unavailable);
            Debug.Log("[voice] No voice backend is connected yet.", this);
            return false;
        }

        _voiceBackend.Join(channelName ?? string.Empty, spatial, pushToTalk ?? pushToTalkDefault);
        _voiceBackend.SetMuted(VoiceMuted);
        SetVoiceState(VoiceState.Ready);
        return true;
    }

    public void LeaveVoice()
    {
        if (_voiceBackend != null)
        {
            _voiceBackend.Leave();
        }
        VoicePushToTalkHeld = false;
        SetVoiceState(VoiceState.Off);
    }

    public void SetMuted(bool muted)
    {
        if (VoiceMuted == muted)
        {
            return;
        }
        VoiceMuted = muted;
        if (_voiceBackend != null)
        {
            _voiceBackend.SetMuted(muted);
        }
        VoiceMuteChanged?.Invoke(VoiceMuted);
    }

    public void SetPushToTalkHeld(bool held)
    {
        if (VoicePushToTalkHeld == held)
        {
            return;
        }
        VoicePushToTalkHeld = held;
        if (_voiceBackend != null)
        {
            _voiceBackend.SetPushToTalk(held);
        }
        VoicePushToTalkChanged?.Invoke(VoicePushToTalkHeld);
    }

    private void SetVoiceState(VoiceState state)
    {
        if (CurrentVoiceState == state)
        {
            return;
        }
        CurrentVoiceState = state;
        VoiceStateChanged?.Invoke(CurrentVoiceState);
    }
}
