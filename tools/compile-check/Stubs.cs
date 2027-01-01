// Signatures only; nothing here runs. The MIDI plugin's are from its public documentation and interface files.
#pragma warning disable
using System;
namespace UnityEngine {
  public class Object { public string name; public static void Destroy(Object o) { } public static T FindAnyObjectByType<T>() where T : Object => null; public static T[] FindObjectsByType<T>() where T : Object => null; public static bool operator ==(Object a, Object b) => true; public static bool operator !=(Object a, Object b) => false; }
  public class Component : Object { public GameObject gameObject; public Transform transform; }
  public class Behaviour : Component { public bool enabled, isActiveAndEnabled; }
  public class MonoBehaviour : Behaviour { public void Invoke(string m, float t) { } public void CancelInvoke(string m) { } }
  public class AndroidJavaObject : IDisposable { public void Dispose() { } public T CallStatic<T>(string n, params object[] a) => default; public void CallStatic(string n, params object[] a) { } public T GetStatic<T>(string n) => default; }
  public class AndroidJavaClass : AndroidJavaObject { public AndroidJavaClass(string n) { } }
  public class GameObject : Object { public GameObject(string n) { } public Transform transform; public GameObject gameObject; public T AddComponent<T>() where T : Component => default; public T GetComponent<T>() => default; public void SetActive(bool b) { } public static GameObject CreatePrimitive(PrimitiveType t) => null; }
  public enum PrimitiveType { Cube, Sphere }
  public class Transform : Component { public Vector3 position, localPosition, localScale, forward; public Quaternion rotation, localRotation; public Vector3 TransformPoint(Vector3 p) => p; public void SetParent(Transform p, bool w) { } public Vector3 InverseTransformPoint(Vector3 p) => p; public void SetPositionAndRotation(Vector3 p, Quaternion q) { } }
  public class RectTransform : Transform { public Vector2 sizeDelta; }
  public struct Vector2 { public float x, y; public static Vector2 zero; public static implicit operator Vector2(Vector3 v) => default; public Vector2(float x, float y) { this.x = x; this.y = y; } }
  public struct Vector3 { public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a; public float x, y, z; public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; } public static Vector3 up, forward, zero; public float sqrMagnitude => 0; public Vector3 normalized => this; public static Vector3 ProjectOnPlane(Vector3 a, Vector3 b) => a; public static Vector3 operator +(Vector3 a, Vector3 b) => a; public static Vector3 operator -(Vector3 a, Vector3 b) => a; public static Vector3 operator *(Vector3 a, float b) => a; }
  public struct Quaternion { public float x, y, z, w; public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; } public static Quaternion Inverse(Quaternion q) => q; public static Quaternion operator *(Quaternion a, Quaternion b) => a; public static Quaternion LookRotation(Vector3 f, Vector3 u) => default; public static Vector3 operator *(Quaternion q, Vector3 v) => v; }
  public struct Pose { public Vector3 position; public Quaternion rotation; }
  public struct Color { public Color(float r, float g, float b) { } public static Color gray, white; }
  public struct Rect { public Vector2 center, size; public Rect(float x, float y, float w, float h) { center = size = default; } }
  public static class Mathf { public static float Clamp(float v, float a, float b) => v; public static float Clamp01(float v) => v; public static float Abs(float f) => f; }
  public static class Time { public static float unscaledTime, realtimeSinceStartup; public static double realtimeSinceStartupAsDouble; }
  public static class Debug { public static void Log(object o) { } }
  public static class Application { public static string persistentDataPath; public static bool isEditor; public static RuntimePlatform platform; } public enum RuntimePlatform { Android } public static class PlayerPrefs { public static string GetString(string k, string d) => d; public static void SetString(string k, string v) { } public static void DeleteKey(string k) { } public static float GetFloat(string k, float d) => d; public static void SetFloat(string k, float v) { } public static void Save() { } }
  public class Camera : Behaviour { public static Camera main; }
  public class Collider : Component { }
  public class Material : Object { }
  public class Mesh : Object { public void Clear() { } public void MarkDynamic() { } public void RecalculateBounds() { } public void SetVertices(System.Collections.Generic.List<Vector3> v) { } public void SetNormals(System.Collections.Generic.List<Vector3> v) { } public void SetTriangles(System.Collections.Generic.List<int> t, int s) { } }
  public class MeshFilter : Component { public Mesh sharedMesh; }
  public class MeshRenderer : Renderer { }
  public class MaterialPropertyBlock { public void SetColor(string n, Color c) { } public void SetFloat(string n, float v) { } }
  public class Renderer : Component { public Material sharedMaterial; public void GetPropertyBlock(MaterialPropertyBlock b) { } public void SetPropertyBlock(MaterialPropertyBlock b) { } }
  public class TooltipAttribute : Attribute { public TooltipAttribute(string s) { } }
  public class GUILayoutOption { }
  public static class GUILayout { public static void BeginArea(Rect r) { } public static void EndArea() { } public static void BeginHorizontal(params GUILayoutOption[] o) { } public static void EndHorizontal() { } public static void Label(string s, params GUILayoutOption[] o) { } public static bool Button(string s, params GUILayoutOption[] o) => false; public static GUILayoutOption Height(float h) => null; }
}
namespace UnityEngine.Android { public static class Permission { public static bool HasUserAuthorizedPermission(string p) => false; public static void RequestUserPermission(string p) { } } }
namespace UnityEngine.Events { public class UnityEvent<T> { public void AddListener(Action<T> a) { } } }
namespace Meta.XR.MRUtilityKit {
  public class MRUKAnchor : UnityEngine.MonoBehaviour { public UnityEngine.Rect? PlaneRect { get; } }
  public sealed class MRUKTrackable : MRUKAnchor { public OVRAnchor.TrackableType TrackableType { get; } public bool IsTracked { get; } public string MarkerPayloadString { get; } }
  public class MRUK : UnityEngine.MonoBehaviour { public static MRUK Instance { get; } public bool EnableWorldLock; public MRUKSettings SceneSettings; public OVRAnchor.TrackerConfiguration TrackerConfiguration { get; }
    public class MRUKSettings { public bool LoadSceneOnStartup; public OVRAnchor.TrackerConfiguration TrackerConfiguration { get; set; } public UnityEngine.Events.UnityEvent<MRUKTrackable> TrackableAdded { get; } public UnityEngine.Events.UnityEvent<MRUKTrackable> TrackableRemoved { get; } } }
}
public struct OVRAnchor { public enum TrackableType { None, Keyboard, QRCode } public struct TrackerConfiguration { public bool QRCodeTrackingEnabled { get; set; } } public enum SaveResult { Success } public enum FetchResult { Success } }
public struct OVRResult<T> { public bool Success => false; public T Status => default; }
public struct OVRResult<V, T> { public bool Success => false; public T Status => default; }
public static class OVRPermissionsRequester { public const string ScenePermission = ""; }
public class OVRSpatialAnchor : UnityEngine.MonoBehaviour { public Guid Uuid => default; public System.Threading.Tasks.Task<bool> WhenLocalizedAsync() => null; public System.Threading.Tasks.Task<OVRResult<OVRAnchor.SaveResult>> SaveAnchorAsync() => null;
  public static System.Threading.Tasks.Task<OVRResult<System.Collections.Generic.List<UnboundAnchor>, OVRAnchor.FetchResult>> LoadUnboundAnchorsAsync(System.Collections.Generic.IEnumerable<Guid> ids, System.Collections.Generic.List<UnboundAnchor> found) => null;
  public struct UnboundAnchor { public System.Threading.Tasks.Task<bool> LocalizeAsync(double timeout = 0) => null; public bool TryGetPose(out UnityEngine.Pose p) { p = default; return false; } public void BindTo(OVRSpatialAnchor a) { } } }
namespace UnityEditor { public static class AssetDatabase { public static T LoadAssetAtPath<T>(string p) where T : UnityEngine.Object => null; } public class EditorWindow : UnityEngine.Object { public static T GetWindow<T>(string t) where T : EditorWindow => null; public void Repaint() { } } public class InitializeOnLoadMethodAttribute : System.Attribute { } public enum EnterPlayModeOptions { None } public static class EditorSettings { public static EnterPlayModeOptions enterPlayModeOptions; } public class MenuItem : System.Attribute { public MenuItem(string s) { } } public static class EditorApplication { public static bool isPlaying, isPaused; } public static class EditorUtility { public static void SetDirty(UnityEngine.Object o) { } } }
namespace TMPro { public enum FontStyles { Normal, Bold } public enum TextAlignmentOptions { Right, Left, BottomLeft, Center } public class TextMeshPro : UnityEngine.MonoBehaviour { public FontStyles fontStyle; public string text; public float fontSize; public UnityEngine.Color color; public TextAlignmentOptions alignment; public UnityEngine.RectTransform rectTransform; } }
namespace Oculus.Interaction.Input { public enum Handedness { Left, Right } public enum HandJointId { HandIndexTip } public interface IHand { Handedness Handedness { get; } bool IsTrackedDataValid { get; } bool GetJointPose(HandJointId id, out UnityEngine.Pose pose); bool GetPointerPose(out UnityEngine.Pose pose); bool GetIndexFingerIsPinching(); } public class Hand : UnityEngine.MonoBehaviour, IHand { public Handedness Handedness => default; public bool IsTrackedDataValid => false; public bool GetJointPose(HandJointId id, out UnityEngine.Pose p) { p = default; return false; } public bool GetPointerPose(out UnityEngine.Pose p) { p = default; return false; } public bool GetIndexFingerIsPinching() => false; } }
namespace Oculus.Interaction.Locomotion { public class FirstPersonLocomotor : UnityEngine.MonoBehaviour { } }
public class OVRCameraRig : UnityEngine.MonoBehaviour { public UnityEngine.Transform trackingSpace { get; private set; } }
public static class OVRInput { [Flags] public enum Controller { Active, LTouch = 1, RTouch = 2 } public enum Axis1D { PrimaryIndexTrigger = 1 } public static bool IsControllerConnected(Controller c) => false; public static bool GetControllerPositionTracked(Controller c) => false; public static UnityEngine.Vector3 GetLocalControllerPosition(Controller c) => default; public static UnityEngine.Quaternion GetLocalControllerRotation(Controller c) => default; public static float Get(Axis1D a, Controller c = Controller.Active) => 0; }
namespace jp.kshoji.unity.midi {
  public interface IMidiDeviceEventHandler { void OnMidiInputDeviceAttached(string deviceId); void OnMidiOutputDeviceAttached(string deviceId); void OnMidiInputDeviceDetached(string deviceId); void OnMidiOutputDeviceDetached(string deviceId); }
  public interface IMidiSystemExclusiveEventHandler { void OnMidiSystemExclusive(string deviceId, int group, byte[] systemExclusive); }
  public class MidiManager : UnityEngine.MonoBehaviour { public static MidiManager Instance; public void RegisterEventHandleObject(UnityEngine.GameObject g) { } public void InitializeMidi(Action a) { } public void TerminateMidi() { } public string GetDeviceName(string id) => ""; public string GetProductId(string id) => ""; public string GetVendorId(string id) => ""; public void SendMidiSystemExclusive(string id, int group, byte[] m) { } public void SendMidiNoteOn(string id, int g, int c, int n, int v) { } public void SendMidiNoteOff(string id, int g, int c, int n, int v) { }
#if UNITY_ANDROID && !UNITY_EDITOR
    public void StartScanBluetoothMidiDevices(int timeout) { }
#endif
  }
}
