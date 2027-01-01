using System.Collections.Generic;
using SynthControl.Core;
using TMPro;
using UnityEngine;

namespace SynthControl.Panel
{
    /// <summary>Shows a <see cref="Drawing"/> on a flat panel: one mesh for each color and layer, and a label for each text.</summary>
    public sealed class PanelView
    {
        const float LayerStep = 0.00035f; // meters. Enough for the Quest's depth buffer at arm's length.
        const int TextLayer = 11;

        sealed class Sheet { public Mesh Mesh; public GameObject Object; public bool Used; }
        sealed class Label { public TextMeshPro Text; public Drawing.Words Shown; public bool On; }

        readonly Dictionary<Drawing.Area, Sheet> _sheets = new Dictionary<Drawing.Area, Sheet>();
        readonly List<Label> _labels = new List<Label>();
        readonly List<Vector3> _corners = new List<Vector3>(), _normals = new List<Vector3>();
        readonly MaterialPropertyBlock _props = new MaterialPropertyBlock();
        readonly Material _material;

        public readonly Transform Root;

        public PanelView(Transform parent, string name, Material material)
        {
            Root = new GameObject(name).transform;
            Root.SetParent(parent, false);
            _material = material;
        }

        // The page's units, from its top left, to meters from the panel's middle. Its front faces -Z.
        static Vector3 At(float x, float y, int layer) =>
            new Vector3((x - FilterPage.Width / 2) * FilterPage.Meter, (FilterPage.Height / 2 - y) * FilterPage.Meter, (2 - layer) * LayerStep);

        public static float PageX(float meters) => meters / FilterPage.Meter + FilterPage.Width / 2;
        public static float PageY(float meters) => FilterPage.Height / 2 - meters / FilterPage.Meter;

        public void Show(Drawing d)
        {
            foreach (var area in d.Areas)
            {
                if (!_sheets.TryGetValue(area, out var sheet))
                {
                    if (area.Triangles.Count == 0) continue;
                    _sheets[area] = sheet = NewSheet(area.Color);
                }
                bool used = area.Triangles.Count > 0;
                if (used != sheet.Used) sheet.Object.SetActive(sheet.Used = used);
                if (!used) continue;
                _corners.Clear();
                _normals.Clear();
                foreach (var (x, y) in area.Corners)
                {
                    _corners.Add(At(x, y, area.Layer));
                    _normals.Add(new Vector3(0, 0, -1));
                }
                sheet.Mesh.Clear();
                sheet.Mesh.SetVertices(_corners);
                sheet.Mesh.SetNormals(_normals);
                sheet.Mesh.SetTriangles(area.Triangles, 0);
                sheet.Mesh.RecalculateBounds();
            }
            for (int i = 0; i < d.Texts.Count || i < _labels.Count; i++)
            {
                if (i >= _labels.Count) _labels.Add(NewLabel());
                Write(_labels[i], i < d.Texts.Count ? d.Texts[i] : default);
            }
        }

        static Color ColorOf(int c) => new Color((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f);

        Sheet NewSheet(int color)
        {
            var go = new GameObject("Shapes " + color.ToString("X6"));
            go.transform.SetParent(Root, false);
            var mesh = new Mesh { name = go.name };
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            if (_material != null) r.sharedMaterial = _material;
            _props.SetColor("_BaseColor", ColorOf(color));
            _props.SetFloat("_Smoothness", 0f); // no shine: it would wash out the colors
            r.SetPropertyBlock(_props);
            return new Sheet { Mesh = mesh, Object = go, Used = true };
        }

        Label NewLabel()
        {
            var go = new GameObject("Text");
            go.transform.SetParent(Root, false);
            return new Label { Text = go.AddComponent<TextMeshPro>(), On = true };
        }

        void Write(Label l, Drawing.Words w)
        {
            bool on = !string.IsNullOrEmpty(w.Text);
            if (on != l.On) l.Text.gameObject.SetActive(l.On = on);
            if (!on || l.Shown.Equals(w)) return;
            l.Shown = w;
            l.Text.text = w.Text;
            l.Text.fontSize = w.Size * FilterPage.Meter * 10f; // TextMeshPro's size is in tenths of a meter
            l.Text.fontStyle = w.Bold ? FontStyles.Bold : FontStyles.Normal;
            l.Text.color = ColorOf(w.Color);
            l.Text.alignment = w.Align < 0 ? TextAlignmentOptions.Left : w.Align == 0 ? TextAlignmentOptions.Center : TextAlignmentOptions.Right;
            l.Text.rectTransform.sizeDelta = new Vector2(w.W * FilterPage.Meter, w.Size * 4f * FilterPage.Meter);
            l.Text.transform.localPosition = At(w.X - w.Align * w.W / 2, w.Y, TextLayer);
        }
    }
}
