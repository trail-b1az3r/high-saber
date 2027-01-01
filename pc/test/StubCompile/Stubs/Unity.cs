// Stand-ins for the Unity types the mod uses. Only what the code calls.
using System;
using System.Collections.Generic;

namespace UnityEngine {
    public struct Vector3 {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => new Vector3(0, 0, 0);
        public static float Distance(Vector3 a, Vector3 b) => 0;
        public static float Dot(Vector3 a, Vector3 b) => 0;
        public static float Angle(Vector3 a, Vector3 b) => 0;
        public static Vector3 operator +(Vector3 a, Vector3 b) => a;
        public static Vector3 operator -(Vector3 a, Vector3 b) => a;
        public static Vector3 operator *(float a, Vector3 b) => b;
    }

    public struct Vector2 { public float x, y; public Vector2(float x, float y) { this.x = x; this.y = y; } }

    public struct Quaternion {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Quaternion identity => new Quaternion(0, 0, 0, 1);
        public static Quaternion Inverse(Quaternion q) => q;
        public static float Angle(Quaternion a, Quaternion b) => 0;
        public static Quaternion operator *(Quaternion a, Quaternion b) => a;
        public static Vector3 operator *(Quaternion a, Vector3 v) => v;
    }

    public struct Color { public float r, g, b, a; public Color(float r, float g, float b, float a = 1) { this.r = r; this.g = g; this.b = b; this.a = a; } }

    public static class ColorUtility { public static bool TryParseHtmlString(string htmlString, out Color color) { color = default; return true; } }

    public struct Plane { public bool SameSide(Vector3 a, Vector3 b) => true; }

    public struct Rect { public float x, y, width, height; public float xMin => x; public Rect(float x, float y, float w, float h) { this.x = x; this.y = y; width = w; height = h; } }

    public class Object {
        public static T FindObjectOfType<T>() where T : class => null;
    }

    public class Component : Object {
        public Transform transform => null;
        public GameObject gameObject => null;
        public T GetComponent<T>() where T : class => null;
        public T GetComponentInParent<T>() where T : class => null;
    }

    public class Behaviour : Component { public bool enabled; public bool isActiveAndEnabled => true; }
    public class MonoBehaviour : Behaviour { }

    public class GameObject : Object {
        public string name;
        public bool activeInHierarchy => false;
        public bool active { get; set; }
        public Transform transform => null;
        public T GetComponent<T>() where T : class => null;
        public T GetComponentInParent<T>() where T : class => null;
        public T AddComponent<T>() where T : class => null;
    }

    public class Transform : Component {
        public Vector3 position, localScale, localEulerAngles;
        public Quaternion rotation;
        public Transform parent;
        public Vector3 InverseTransformPoint(Vector3 p) => p;
        public Vector3 TransformPoint(Vector3 p) => p;
    }
    public class RectTransform : Transform { public Rect rect => default; }

    public static class Application { public static string version => ""; }

    public static class Time {
        public static float timeScale => 1;
        public static float deltaTime => 0;
    }

    public static class Mathf {
        public static int RoundToInt(float f) => (int)f;
        public static float Max(float a, float b) => Math.Max(a, b);
    }

    public enum TextureFormat { RGBA32 }
    public enum TextureWrapMode { Clamp }

    public class Texture2D : Object {
        public int width, height;
        public TextureWrapMode wrapMode;
        public Texture2D(int width, int height, TextureFormat format, bool mipChain) { this.width = width; this.height = height; }
        public Texture2D(int width, int height) { this.width = width; this.height = height; }
        public void LoadRawTextureData(byte[] data) { }
        public void Apply() { }
        public bool LoadImage(byte[] data) => true;
    }

    public class Sprite : Object {
        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot) => new Sprite();
    }

    public class Canvas : MonoBehaviour { public Canvas rootCanvas => this; }
    public class Avatar : Object { }

    namespace EventSystems {
        public struct RaycastResult { public Vector3 worldPosition; public bool isValid => true; }
        public class PointerEventData { public RaycastResult pointerCurrentRaycast { get; set; } }
        public interface IPointerEnterHandler { void OnPointerEnter(PointerEventData data); }
        public interface IPointerExitHandler { void OnPointerExit(PointerEventData data); }
    }

    namespace UI {
        public class Image : MonoBehaviour { public Sprite sprite { get; set; } public bool preserveAspect { get; set; } public bool raycastTarget { get; set; } }
        public class Button : MonoBehaviour { public bool interactable; }
    }

    namespace XR {
        public enum XRNode { Head, RightHand }
        public class InputDevice { public string name; }
        public static class InputDevices {
            public static void GetDevicesAtXRNode(XRNode node, List<InputDevice> devices) { }
        }
    }
}

namespace TMPro {
    public class TextMeshProUGUI : UnityEngine.MonoBehaviour { public string text; }
}
