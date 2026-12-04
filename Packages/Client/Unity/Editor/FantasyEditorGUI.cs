using UnityEditor;
using UnityEngine;

namespace Fantasy.Editor
{
    /// <summary>
    /// Fantasy 编辑器界面共用的配色、样式和版本横幅（FantasyRuntime 的 Inspector 和程序集注册窗口都用它）。
    /// </summary>
    internal static class FantasyEditorGUI
    {
        public const float BannerHeight = 84f;

        // 横幅固定用深色，浅色/深色主题下看起来一致。
        public static readonly Color BannerBackground = new Color(0.09f, 0.10f, 0.14f);
        public static readonly Color BannerGlow = new Color(0.36f, 0.30f, 0.85f, 0.18f);
        public static readonly Color AccentA = new Color(0.47f, 0.38f, 1.00f);
        public static readonly Color AccentB = new Color(0.20f, 0.78f, 0.95f);
        public static readonly Color Subtle = new Color(0.62f, 0.65f, 0.75f);
        public static readonly Color Green = new Color(0.32f, 0.82f, 0.45f);
        public static readonly Color Yellow = new Color(0.98f, 0.76f, 0.25f);
        public static readonly Color Red = new Color(0.95f, 0.36f, 0.36f);
        public static readonly Color Grey = new Color(0.55f, 0.55f, 0.58f);

        /// <summary>卡片底色：深色主题下略亮一点，浅色主题下略暗一点。</summary>
        public static Color CardBackground => EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.045f) : new Color(0f, 0f, 0f, 0.05f);
        public static Color CardHover => EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.075f) : new Color(0f, 0f, 0f, 0.08f);
        public static Color MutedText => EditorGUIUtility.isProSkin ? new Color(0.62f, 0.63f, 0.66f) : new Color(0.38f, 0.39f, 0.42f);

        private static GUIStyle _title;
        private static GUIStyle _subtitle;
        private static GUIStyle _version;
        private static GUIStyle _state;

        public static void DrawRounded(Rect rect, Color color, float radius)
        {
            GUI.DrawTexture(rect, EditorGUIUtility.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, radius);
        }

        public static void DrawDot(Rect rect, Color color)
        {
            DrawRounded(rect, color, rect.width * 0.5f);
        }

        /// <summary>
        /// 版本横幅：左边是名称和副标题，右边是版本号胶囊（点击复制）和一个状态标记。
        /// </summary>
        /// <param name="fullVersion">"产品名 版本号"，比如 "Fantasy.Next.Unity 1.0.0"；不传时用 <see cref="FantasyRuntime.VERSION"/>。别的包的面板传自己的。</param>
        public static void DrawBanner(string subtitle, string state, Color stateColor, string fullVersion = null)
        {
            CreateStyles();
            fullVersion ??= FantasyRuntime.VERSION;
            var (product, version) = SplitVersion(fullVersion);

            var rect = GUILayoutUtility.GetRect(0f, BannerHeight, GUILayout.ExpandWidth(true));
            rect.y += 4f;
            rect.height -= 8f;

            // 底色 + 右侧一层淡紫色光晕 + 左侧双色强调条 + 底部渐变细线
            GUI.DrawTexture(rect, EditorGUIUtility.whiteTexture, ScaleMode.StretchToFill, false, 0f, BannerBackground, 0f, 6f);
            var glow = new Rect(rect.xMax - rect.width * 0.45f, rect.y, rect.width * 0.45f, rect.height);
            DrawRounded(glow, BannerGlow, 6f);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y + 8f, 4f, rect.height * 0.5f - 8f), AccentA);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y + rect.height * 0.5f, 4f, rect.height * 0.5f - 8f), AccentB);
            var line = new Rect(rect.x + 14f, rect.yMax - 2f, rect.width - 28f, 1f);
            EditorGUI.DrawRect(new Rect(line.x, line.y, line.width * 0.5f, 1f), new Color(AccentA.r, AccentA.g, AccentA.b, 0.6f));
            EditorGUI.DrawRect(new Rect(line.x + line.width * 0.5f, line.y, line.width * 0.5f, 1f), new Color(AccentB.r, AccentB.g, AccentB.b, 0.6f));

            // 左：名称
            GUI.Label(new Rect(rect.x + 18f, rect.y + 12f, rect.width - 150f, 30f), "FANTASY NEXT", _title);
            GUI.Label(new Rect(rect.x + 20f, rect.y + 44f, rect.width - 150f, 18f), $"{product}  ·  {subtitle}", _subtitle);

            // 右：版本号胶囊（点击复制）+ 状态
            var versionText = new GUIContent($"v{version}", "点击复制版本号");
            var size = _version.CalcSize(versionText);
            var pill = new Rect(rect.xMax - size.x - 34f, rect.y + 14f, size.x + 20f, 28f);
            DrawRounded(new Rect(pill.x - 1f, pill.y - 1f, pill.width + 2f, pill.height + 2f), AccentB, 15f);
            DrawRounded(pill, AccentA, 14f);
            GUI.Label(pill, versionText, _version);
            EditorGUIUtility.AddCursorRect(pill, MouseCursor.Link);

            if (Event.current.type == EventType.MouseDown && pill.Contains(Event.current.mousePosition))
            {
                EditorGUIUtility.systemCopyBuffer = fullVersion;
                Debug.Log($"已复制：{fullVersion}");
                Event.current.Use();
            }

            _state.normal.textColor = stateColor;
            var stateSize = _state.CalcSize(new GUIContent(state));
            var stateRect = new Rect(pill.xMax - stateSize.x - 2f, pill.yMax + 8f, stateSize.x, 16f);
            DrawDot(new Rect(stateRect.x - 11f, stateRect.y + 5f, 7f, 7f), stateColor);
            GUI.Label(stateRect, state, _state);

            EditorGUILayout.Space(2f);
        }

        private static (string Product, string Version) SplitVersion(string value)
        {
            var index = value.LastIndexOf(' ');
            return index < 0 ? ("Fantasy", value) : (value.Substring(0, index), value.Substring(index + 1));
        }

        private static void CreateStyles()
        {
            if (_title != null)
            {
                return;
            }

            _title = new GUIStyle(EditorStyles.boldLabel) { fontSize = 24, fontStyle = FontStyle.Bold };
            _title.normal.textColor = Color.white;
            _subtitle = new GUIStyle(EditorStyles.miniLabel) { fontSize = 11 };
            _subtitle.normal.textColor = Subtle;
            _version = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
            _version.normal.textColor = Color.white;
            _state = new GUIStyle(EditorStyles.miniBoldLabel) { fontSize = 10 };
        }
    }
}
