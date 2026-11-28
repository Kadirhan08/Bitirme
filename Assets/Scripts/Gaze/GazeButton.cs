using System;
using UnityEngine;

public class GazeButton : MonoBehaviour
{
    public event Action Selected;
    public bool Interactable = true;
    public bool Active;
    public string Label { get => text != null ? text.text : ""; set { if (text != null) text.text = value; } }

    public static readonly Color Normal = new Color(0.08f, 0.08f, 0.1f, 0.78f);
    public static readonly Color ActiveColor = new Color(0.1f, 0.3f, 0.6f, 0.85f);
    public static readonly Color Disabled = new Color(0.15f, 0.15f, 0.15f, 0.5f);
    public static readonly Color HoverEdge = new Color(1f, 0.85f, 0.1f, 1f);
    public static readonly Color ReadyEdge = new Color(0.2f, 1f, 0.3f, 1f);

    Material bgMat, edgeMat;
    Transform edge, fill, bgT;
    TextMesh text;
    float hover01;
    float flashUntil;

    public void Build(string label, float width, float height)
    {
        edge = Quad("Edge", width * 1.06f + 0.006f, height * 1.12f + 0.006f, 0.002f, out edgeMat);
        bgT = Quad("Bg", width, height, 0f, out bgMat);
        fill = Quad("Dwell", width, height * 0.12f, -0.001f, out var fillMat).transform;
        fillMat.color = ReadyEdge;
        fill.localPosition = new Vector3(0f, -height * 0.44f, -0.001f);
        var col = gameObject.AddComponent<BoxCollider>();
        col.size = new Vector3(width, height, 0.02f);

        var tgo = new GameObject("Label");
        tgo.transform.SetParent(transform, false);
        tgo.transform.localPosition = new Vector3(0f, 0f, -0.003f);
        text = HeadHud.MakeText(tgo, TextAnchor.MiddleCenter, height * 0.42f);
        text.text = label;
        Refresh();
    }

    Transform Quad(string name, float w, float h, float z, out Material mat)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = name;
        Destroy(q.GetComponent<Collider>());
        q.transform.SetParent(transform, false);
        q.transform.localPosition = new Vector3(0f, 0f, z);
        q.transform.localScale = new Vector3(w, h, 1f);
        mat = new Material(Shader.Find("Sprites/Default"));
        q.GetComponent<Renderer>().sharedMaterial = mat;
        return q.transform;
    }

    public void SetHover(float progress) { hover01 = progress; Refresh(); }

    public void Flash() { flashUntil = Time.unscaledTime + 0.4f; }

    public void Invoke()
    {
        if (!Interactable) return;
        Flash();
        Selected?.Invoke();
    }

    void Update() { Refresh(); }

    void Refresh()
    {
        if (bgMat == null) return;
        bool flashing = Time.unscaledTime < flashUntil;
        if (!flashing) flashUntil = 0f;
        bgMat.color = flashing ? new Color(0.15f, 0.6f, 0.2f, 0.9f) : !Interactable ? Disabled : Active ? ActiveColor : Normal;
        bool hovered = hover01 >= 0f && Interactable;
        edge.gameObject.SetActive(hovered || flashing);
        edgeMat.color = hover01 >= 1f || flashing ? ReadyEdge : HoverEdge;
        fill.gameObject.SetActive(hovered && hover01 < 1f);
        if (hovered && hover01 < 1f)
        {
            float w = bgT.localScale.x;
            fill.localScale = new Vector3(Mathf.Max(0.001f, w * hover01), fill.localScale.y, 1f);
            fill.localPosition = new Vector3(-w * 0.5f * (1f - hover01), fill.localPosition.y, fill.localPosition.z);
        }
        if (text != null) text.color = Interactable ? Color.white : new Color(1f, 1f, 1f, 0.5f);
    }
}
