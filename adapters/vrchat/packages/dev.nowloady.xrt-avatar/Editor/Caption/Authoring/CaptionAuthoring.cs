using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace XrtAvatarPlugin.Presentation
{
    /// <summary>Common caption preset selection and preview text for Unity authoring.</summary>
    public static class CaptionAuthoring
    {
        private static readonly string[] PresetLabels = { "Horizontal", "Portrait", "Board" };
        public const string DefaultPreviewText = "The entrance is on the right.\nWe'll wait near the stairs.";
        public const string Sketchbook = "sketchbook";
        private static bool showLayout;

        public static int ConfigureMaterial(Material material, string preset, int columns = 0)
        {
            if (columns == 0) columns = string.Equals(preset, "portrait", StringComparison.OrdinalIgnoreCase) ? 8 : 32;
            material.SetFloat("_Columns", columns);
            bool book = preset == Sketchbook;
            bool board = book || string.Equals(preset, "board", StringComparison.OrdinalIgnoreCase);
            material.SetFloat("_Sketchbook", book ? 1 : 0);
            if (book) material.EnableKeyword("_XRT_BOOK");
            else material.DisableKeyword("_XRT_BOOK");
            material.SetFloat("_NaturalLayout", board ? 1 : 0);
            material.SetFloat("_HideWhenEmpty", board ? 0 : 1);
            material.SetColor("_Color", board ? new Color(.208f, .259f, .302f, 1) : Color.white);
            material.SetColor("_OutlineColor", new Color(.04f, .05f, .07f, .85f));
            material.SetFloat("_OutlineWidth", board ? 0 : .10f);
            material.SetColor("_BackgroundColor", board ? new Color(.96f, .97f, .95f, 1) : Color.clear);
            material.SetColor("_BorderColor", new Color(.25f, .34f, .39f, 1));
            material.SetFloat("_BorderWidth", board ? .012f : 0);
            material.SetFloat("_CornerRadius", .08f);
            Vector3 size = Dimensions(preset);
            int layoutColumns = string.Equals(preset, "portrait", StringComparison.OrdinalIgnoreCase) ? 8 : 32;
            float inset = (material.GetFloat("_Padding") + material.GetFloat("_BorderWidth")) * size.y;
            material.SetFloat("_FontSize", Mathf.Min((size.x - 2 * inset) / layoutColumns,
                (size.y - 2 * inset) / (Mathf.CeilToInt(128f / layoutColumns) * 1.25f)));
            if (board) material.SetFloat("_FontSize", .08f);
            if (book)
            {
                material.SetColor("_BackgroundColor", new Color(.997f, .987f, .971f, 1));
                material.SetColor("_BorderColor", new Color(.18f, .21f, .32f, 1));
                material.SetColor("_Color", new Color(.135f, .106f, .15f, 1));
                material.SetFloat("_BorderWidth", 0);
                material.SetFloat("_Padding", .052f);
                material.SetFloat("_CornerRadius", .025f);
                material.SetFloat("_FontSize", .055f);
            }
            return columns;
        }

        public static Vector3 Dimensions(string preset) => preset == Sketchbook
            ? new Vector3(SketchbookMesh.Width, SketchbookMesh.Height, 1)
            : string.Equals(preset, "portrait", StringComparison.OrdinalIgnoreCase)
            ? new Vector3(.24f, .60f, 1)
            : string.Equals(preset, "board", StringComparison.OrdinalIgnoreCase)
                ? new Vector3(.28f, .28f * 2f / 3f, 1) : new Vector3(.64f, .10f, 1);

        public static void DrawAppearance(Material material)
        {
            if (material == null) return;
            GUILayout.Label("Appearance", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            bool natural = material.GetFloat("_NaturalLayout") > .5f;
            float size = EditorGUILayout.Slider(natural ? "Max text size" : "Text size", material.GetFloat("_FontSize"), .005f, .12f);
            Color text = EditorGUILayout.ColorField("Text", material.GetColor("_Color"));
            Color outline = EditorGUILayout.ColorField("Outline", material.GetColor("_OutlineColor"));
            float outlineWidth = EditorGUILayout.Slider("Outline width (%)", material.GetFloat("_OutlineWidth") * 100, 0, 25);
            Color background = EditorGUILayout.ColorField("Background", material.GetColor("_BackgroundColor"));
            Color border = EditorGUILayout.ColorField(material.GetFloat("_Sketchbook") > .5f ? "Cover and border" : "Border", material.GetColor("_BorderColor"));
            float width = EditorGUILayout.Slider("Border width (%)", material.GetFloat("_BorderWidth") * 100, 0, 8);
            float padding = material.GetFloat("_Padding"), radius = material.GetFloat("_CornerRadius");
            float spacing = material.GetFloat("_CellAspect");
            bool hideEmpty = material.GetFloat("_HideWhenEmpty") > .5f;
            bool changed = GUI.changed;
            showLayout = EditorGUILayout.Foldout(showLayout, "Layout", true);
            GUI.changed = changed;
            if (showLayout)
            {
                EditorGUI.indentLevel++;
                natural = EditorGUILayout.Toggle("Natural layout", natural);
                spacing = EditorGUILayout.Slider("Line spacing", spacing, 1, 2);
                padding = EditorGUILayout.Slider("Padding (%)", padding * 100, 0, 20) / 100;
                radius = EditorGUILayout.Slider("Corner radius (%)", radius * 100, 0, 20) / 100;
                hideEmpty = EditorGUILayout.Toggle("Hide when empty", hideEmpty);
                EditorGUI.indentLevel--;
            }
            if (!EditorGUI.EndChangeCheck()) return;
            Undo.RecordObject(material, "Caption appearance");
            material.SetFloat("_FontSize", size);
            material.SetFloat("_NaturalLayout", natural ? 1 : 0);
            material.SetColor("_Color", text);
            material.SetColor("_OutlineColor", outline);
            material.SetFloat("_OutlineWidth", outlineWidth / 100);
            material.SetColor("_BackgroundColor", background);
            material.SetColor("_BorderColor", border);
            material.SetFloat("_BorderWidth", width / 100);
            material.SetFloat("_CellAspect", spacing);
            material.SetFloat("_Padding", padding);
            material.SetFloat("_CornerRadius", radius);
            material.SetFloat("_HideWhenEmpty", hideEmpty ? 1 : 0);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            SceneView.RepaintAll();
        }

        public static void SetPreview(Material material, string text, int columns)
        {
            if (columns < 8 || columns > 32) throw new ArgumentOutOfRangeException(nameof(columns));
            var glyphs = PreviewGlyphs(text, columns);
            for (int i = 0; i < CaptionAssets.SlotCount; i++)
            {
                int code = i < glyphs.Count ? glyphs[i] : 0;
                material.SetFloat(CaptionAssets.ByteProperty(i * 2), code >> 8);
                material.SetFloat(CaptionAssets.ByteProperty(i * 2 + 1), code & 255);
            }
        }

        private static List<char> PreviewGlyphs(string text, int columns)
        {
            var input = new StringBuilder();
            string value = text ?? string.Empty;
            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
                if (char.IsHighSurrogate(character) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                { input.Append('\uFFFD'); i++; }
                else if (char.IsSurrogate(character)) input.Append('\uFFFD');
                else input.Append(char.IsControl(character) && character != '\n' ? ' ' : character);
            }
            var glyphs = new List<char>();
            string[] lines = input.ToString().Normalize(NormalizationForm.FormC).Trim().Split('\n');
            bool previousEmpty = false;
            for (int lineIndex = 0; lineIndex < lines.Length && glyphs.Count <= CaptionAssets.SlotCount; lineIndex++)
            {
                if (lineIndex > 0)
                {
                    int remaining = columns - glyphs.Count % columns;
                    if (remaining != columns || previousEmpty) Pad(glyphs, remaining);
                }
                string line = lines[lineIndex].Trim();
                previousEmpty = line.Length == 0;
                if (previousEmpty) continue;
                string[] words = Regex.Split(line, @"\s+");
                for (int wordIndex = 0; wordIndex < words.Length && glyphs.Count <= CaptionAssets.SlotCount; wordIndex++)
                {
                    string word = words[wordIndex];
                    int column = glyphs.Count % columns;
                    if (wordIndex > 0 && column != 0)
                    {
                        if (word.Length <= columns && column + word.Length + 1 > columns) Pad(glyphs, columns - column);
                        else glyphs.Add(' ');
                    }
                    foreach (char character in word)
                    {
                        if (glyphs.Count > CaptionAssets.SlotCount) break;
                        glyphs.Add(character);
                    }
                }
            }
            if (glyphs.Count > CaptionAssets.SlotCount)
            {
                glyphs.RemoveRange(CaptionAssets.SlotCount, glyphs.Count - CaptionAssets.SlotCount);
                glyphs[CaptionAssets.SlotCount - 1] = '\u2026';
            }
            return glyphs;
        }
        private static void Pad(List<char> glyphs, int count)
        {
            for (int i = 0; i < count && glyphs.Count <= CaptionAssets.SlotCount; i++) glyphs.Add('\0');
        }

        public static MeshRenderer DrawObjectPicker(MeshRenderer[] renderers, ref int selectedIndex)
        {
            if (renderers == null || renderers.Length == 0) { selectedIndex = -1; return null; }
            selectedIndex = Mathf.Clamp(selectedIndex, 0, renderers.Length - 1);
            var names = new string[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
                names[i] = renderers[i] == null ? "Missing text object" : renderers[i].name;
            selectedIndex = EditorGUILayout.Popup("Text object", selectedIndex, names);
            return renderers[selectedIndex];
        }

        // Remove the generated text only; a user's replacement renderer or prop stays intact.
        public static void RemoveObject(MeshRenderer renderer, Mesh ownedMesh, Material ownedMaterial,
            params Component[] ownedComponents)
        {
            if (renderer == null) return;
            var target = renderer.gameObject;
            var filter = target.GetComponent<MeshFilter>();
            var materials = renderer.sharedMaterials;
            bool ownsSurface = ownedMesh != null && ownedMaterial != null &&
                filter != null && filter.sharedMesh == ownedMesh &&
                materials.Length == 1 && materials[0] == ownedMaterial;
            ownedComponents = ownedComponents ?? Array.Empty<Component>();
            bool wholeObject = ownsSurface && target.transform.childCount == 0;
            foreach (var component in target.GetComponents<Component>())
                if (component == null || (component != target.transform && component != filter &&
                    component != renderer && Array.IndexOf(ownedComponents, component) < 0)) wholeObject = false;
            if (wholeObject) { Undo.DestroyObjectImmediate(target); return; }
            foreach (var component in ownedComponents)
                if (component != null && component.gameObject == target && component != target.transform &&
                    component != renderer && component != filter) Undo.DestroyObjectImmediate(component);
            if (ownsSurface)
            {
                Undo.DestroyObjectImmediate(renderer);
                Undo.DestroyObjectImmediate(filter);
            }
        }

        public static int DrawPresets(int selectedPreset, bool sketchbook = false)
        {
            selectedPreset = Mathf.Clamp(selectedPreset, 0, PresetLabels.Length - 1);
            using (new EditorGUILayout.HorizontalScope())
            {
                var labelStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
                for (int value = 0; value < PresetLabels.Length; value++)
                {
                    Rect area = GUILayoutUtility.GetRect(80, 66, GUILayout.ExpandWidth(true));
                    bool selected = selectedPreset == value;
                    if (GUI.Toggle(area, selected, GUIContent.none, "Button") && !selected) selectedPreset = value;
                    var shape = value == 1
                        ? new Rect(area.center.x - 8, area.y + 9, 16, 25)
                        : new Rect(area.center.x - 20, area.y + 15, 40, 15);
                    Handles.BeginGUI();
                    Handles.color = EditorGUIUtility.isProSkin ? new Color(.8f, .8f, .8f) : new Color(.35f, .4f, .42f);
                    Handles.DrawAAPolyLine(1.5f, new Vector3(shape.x, shape.y), new Vector3(shape.xMax, shape.y),
                        new Vector3(shape.xMax, shape.yMax), new Vector3(shape.x, shape.yMax), new Vector3(shape.x, shape.y));
                    for (int row = 0; row < (value == 1 ? 4 : 2); row++)
                    {
                        float y = shape.y + 5 + row * 4;
                        Handles.DrawAAPolyLine(1, new Vector3(shape.x + 4, y), new Vector3(shape.xMax - 4, y));
                    }
                    if (value == 2 && sketchbook)
                    {
                        for (int ring = 0; ring < 7; ++ring)
                        {
                            float x = shape.x + 5 + ring * 5;
                            Handles.DrawAAPolyLine(1.6f, new Vector3(x, shape.y - 2.5f), new Vector3(x, shape.y + 2.5f));
                        }
                    }
                    else if (value == 2)
                        Handles.DrawAAPolyLine(1.5f, new Vector3(shape.x + 7, shape.yMax + 3),
                            new Vector3(shape.x + 12, shape.yMax - 2), new Vector3(shape.x + 18, shape.yMax + 3));
                    Handles.EndGUI();
                    GUI.Label(new Rect(area.x, area.yMax - 23, area.width, 18), value == 2 && sketchbook ? "Sketchbook" : PresetLabels[value], labelStyle);
                }
            }
            return selectedPreset;
        }

    }

    /// <summary>Renders the installed material with its real mesh and bundled font.</summary>
    public sealed class CaptionPreview : IDisposable
    {
        private PreviewRenderUtility preview;
        private Material material;
        private Material sourceMaterial;
        private Mesh mesh;
        private bool boundPages;
        private Texture cachedTexture;
        private string cachedPreset, cachedText;
        private Vector2 cachedRect;
        private Vector3 cachedSize;
        private int cachedVersion, cachedColumns;
        private float cachedDpi;

        public void Invalidate() => cachedTexture = null;

        public void Draw(Rect rect, string preset, string text, Material installedMaterial = null, int columns = 0,
            Transform target = null)
        {
            if (Event.current.type != EventType.Repaint) return;
            try
            {
                int resolvedColumns = columns;
                if (installedMaterial != null)
                    resolvedColumns = Mathf.Clamp(Mathf.RoundToInt(installedMaterial.GetFloat("_Columns")), 8, 32);
                else if (resolvedColumns == 0)
                    resolvedColumns = string.Equals(preset, "portrait", StringComparison.OrdinalIgnoreCase) ? 8 : 32;
                Vector3 size = CaptionAuthoring.Dimensions(preset);
                if (target != null)
                {
                    Matrix4x4 matrix = target.localToWorldMatrix;
                    float reference = Mathf.Max(matrix.MultiplyVector(Vector3.forward).magnitude, .00001f);
                    size = new Vector3(matrix.MultiplyVector(Vector3.right).magnitude / reference,
                        matrix.MultiplyVector(Vector3.up).magnitude / reference, 1);
                }
                int version = installedMaterial == null ? 0 : EditorUtility.GetDirtyCount(installedMaterial);
                if (cachedTexture != null && sourceMaterial == installedMaterial && cachedVersion == version &&
                    cachedPreset == preset && cachedText == text && cachedRect == rect.size && cachedSize == size &&
                    cachedColumns == resolvedColumns && cachedDpi == EditorGUIUtility.pixelsPerPoint)
                {
                    GUI.DrawTexture(rect, cachedTexture, ScaleMode.StretchToFill, false);
                    return;
                }
                if (preview == null) preview = new PreviewRenderUtility();
                bool book = installedMaterial == null ? preset == CaptionAuthoring.Sketchbook :
                    installedMaterial.HasProperty("_Sketchbook") && installedMaterial.GetFloat("_Sketchbook") > .5f;
                if (mesh == null || boundPages != book)
                {
                    if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                    mesh = CaptionAssets.CreateMesh(book);
                    boundPages = book;
                }
                if (material == null || sourceMaterial != installedMaterial)
                {
                    if (material != null) UnityEngine.Object.DestroyImmediate(material);
                    material = CaptionAssets.CreateMaterial();
                    sourceMaterial = installedMaterial;
                }
                columns = CaptionAuthoring.ConfigureMaterial(material, preset, columns);
                if (installedMaterial != null)
                {
                    material.CopyPropertiesFromMaterial(installedMaterial);
                    columns = Mathf.Clamp(Mathf.RoundToInt(material.GetFloat("_Columns")), 8, 32);
                }
                CaptionAuthoring.SetPreview(material, text, columns);
                preview.BeginPreview(rect, GUIStyle.none);
                var camera = preview.camera;
                camera.orthographic = true;
                camera.aspect = rect.width / rect.height;
                camera.orthographicSize = Mathf.Max(size.y * .5f, size.x * .5f / camera.aspect) * 1.15f;
                camera.transform.position = new Vector3(0, 0, -2);
                camera.transform.rotation = Quaternion.identity;
                camera.clearFlags = CameraClearFlags.Color;
                camera.backgroundColor = new Color(.91f, .94f, .94f);
                preview.DrawMesh(mesh, Matrix4x4.TRS(Vector3.zero, Quaternion.identity, size), material, 0);
                camera.Render();
                cachedTexture = preview.EndPreview();
                cachedPreset = preset;
                cachedText = text;
                cachedRect = rect.size;
                cachedSize = size;
                cachedVersion = version;
                cachedColumns = resolvedColumns;
                cachedDpi = EditorGUIUtility.pixelsPerPoint;
                GUI.DrawTexture(rect, cachedTexture, ScaleMode.StretchToFill, false);
            }
            catch (Exception failure)
            {
                // A failed preview must not leave a render target active for the editor.
                preview?.Cleanup();
                preview = null;
                cachedTexture = null;
                GUI.Label(rect, failure.Message, EditorStyles.wordWrappedMiniLabel);
            }
        }

        public void Dispose()
        {
            preview?.Cleanup();
            preview = null;
            cachedTexture = null;
            if (material != null) UnityEngine.Object.DestroyImmediate(material);
            if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
            material = null;
            sourceMaterial = null;
            mesh = null;
        }
    }
}
