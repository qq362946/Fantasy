using System.Linq;
using Fantasy.Helper;
using UnityEditor;
using UnityEngine;
using static Fantasy.Editor.FantasyEditorGUI;

// 编辑器程序集没有消息/协议，不需要生成注册代码。
[assembly: Fantasy.SourceGenerator.DisableSourceGenerator]
// 实体包（com.fantasy.next.unity.entitas）的面板复用这里的横幅和配色。
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Fantasy-Next.Unity.Entitas.Editor")]

namespace Fantasy.Editor
{
    /// <summary>
    /// FantasyRuntime 的 Inspector：顶部是版本横幅，播放模式下显示运行状态和每个连接的情况。
    /// </summary>
    [CustomEditor(typeof(FantasyRuntime))]
    public sealed class FantasyRuntimeEditor : UnityEditor.Editor
    {
        private GUIStyle _section;
        private GUIStyle _coloredLabel;

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            CreateStyles();
            var running = Application.isPlaying && Client.Context != null;
            FantasyEditorGUI.DrawBanner("Network Runtime", running ? "RUNNING" : "STOPPED", running ? Green : Grey);

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("进入播放模式后显示运行状态。", MessageType.Info);
                return;
            }

            if (Client.Context == null)
            {
                EditorGUILayout.HelpBox("客户端未启动或已关闭。", MessageType.Warning);
                return;
            }

            DrawRuntime();
            DrawSessions();
        }

        #region Status

        private void DrawRuntime()
        {
            Section("运行时");

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("单条消息上限", FormatBytes(Client.MaxMessageSize));
                EditorGUILayout.LabelField("待执行回调", Client.Context.Count.ToString());
                EditorGUILayout.LabelField("计时器", Client.TimerScheduler.Count.ToString());

                var assemblies = AssemblyManifest.Manifests.Values.Select(m => m.AssemblyName).OrderBy(n => n).ToArray();
                EditorGUILayout.LabelField("已注册程序集", assemblies.Length == 0 ? "无（在菜单 Fantasy → 程序集注册 里注册）" : string.Join(", ", assemblies));
            }
        }

        private void DrawSessions()
        {
            var sessions = Session.All.ToArray();
            Section($"连接（{sessions.Length}）");

            if (sessions.Length == 0)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("当前没有连接。", EditorStyles.miniLabel);
                }

                return;
            }

            var now = TimeHelper.TickCount64;

            foreach (var session in sessions.OrderBy(s => s.Id))
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    var connected = !session.IsDisposed;
                    _coloredLabel.normal.textColor = connected ? Green : Grey;
                    EditorGUILayout.LabelField($"Session #{session.Id}", connected ? "● 已连接" : "○ 已断开", _coloredLabel);
                    EditorGUILayout.LabelField("服务器", session.RemoteAddress ?? "-");

                    if (session.HeartbeatTimeout > 0)
                    {
                        // 离心跳超时越近颜色越警示：过半变黄，超过变红。
                        var elapsed = now - session.LastReceiveTime;
                        var ratio = (float)elapsed / session.HeartbeatTimeout;
                        _coloredLabel.normal.textColor = ratio < 0.5f ? Green : ratio < 1f ? Yellow : Red;
                        EditorGUILayout.LabelField("最后收到数据", $"{elapsed / 1000f:0.0} 秒前（超时 {session.HeartbeatTimeout / 1000f:0.#} 秒）", _coloredLabel);
                    }
                    else
                    {
                        EditorGUILayout.LabelField("心跳检测", "关闭");
                    }

                    EditorGUILayout.LabelField("等待中的 RPC", session.Callback.Count.ToString());
                }
            }
        }

        private void Section(string title)
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField(title, _section);
        }

        private static string FormatBytes(int bytes)
        {
            return bytes >= 1024 * 1024 ? $"{bytes / 1024f / 1024f:0.##} MB ({bytes:N0} B)" : $"{bytes / 1024f:0.##} KB ({bytes:N0} B)";
        }

        #endregion

        private void CreateStyles()
        {
            if (_section != null)
            {
                return;
            }

            _section = new GUIStyle(EditorStyles.boldLabel) { fontSize = 12 };
            _coloredLabel = new GUIStyle(EditorStyles.label) { fontStyle = FontStyle.Bold };
        }
    }
}
