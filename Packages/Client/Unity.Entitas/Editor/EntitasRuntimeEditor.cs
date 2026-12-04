using System;
using System.Collections.Generic;
using Fantasy.Editor;
using UnityEditor;
using UnityEngine;
using static Fantasy.Editor.FantasyEditorGUI;

// 编辑器程序集里没有实体和协议，不需要生成注册代码。
[assembly: Fantasy.SourceGenerator.DisableSourceGenerator]

namespace Fantasy.Entitas.Editor
{
    /// <summary>
    /// EntitasRuntime（[Fantasy.Entitas] 物体）的 Inspector：样式和 FantasyRuntime 的一致，
    /// 播放模式下显示有多少个 Scene、每个 Scene 下有多少实体，展开可以看到各类型的数量。只在编辑器里有，不会打进包里。
    ///
    /// 实体可能有几万个、类型上百种，所以：
    ///   · 只统计展开的 Scene，并且每 0.5 秒才重新统计一次，不是每次重绘都遍历全部实体；
    ///   · 每个 Scene 默认只列数量最多的 20 种类型，其余的合成一行，可以点开或者用筛选框找。
    /// </summary>
    [CustomEditor(typeof(EntitasRuntime))]
    public sealed class EntitasRuntimeEditor : UnityEditor.Editor
    {
        private const int MaxRows = 20;
        private const double RefreshInterval = 0.5;
        private const float RowHeight = 18f;

        private GUIStyle _section;
        private GUIStyle _name;
        private GUIStyle _count;

        private string _filter = string.Empty;
        private bool _initialized;
        private double _lastRefresh;
        // 展开的 Scene、点了"显示全部"的 Scene（按 RuntimeId）。
        private readonly HashSet<long> _expanded = new HashSet<long>();
        private readonly HashSet<long> _showAll = new HashSet<long>();
        // 展开的 Scene 各类型的数量，从多到少。
        private readonly Dictionary<long, List<KeyValuePair<Type, int>>> _types = new Dictionary<long, List<KeyValuePair<Type, int>>>();
        private readonly Dictionary<Type, int> _counter = new Dictionary<Type, int>();
        private readonly List<Scene> _scenes = new List<Scene>();

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            CreateStyles();
            var running = Application.isPlaying;
            FantasyEditorGUI.DrawBanner("Entity Runtime", running ? "RUNNING" : "STOPPED", running ? Green : Grey, EntitasRuntime.VERSION);

            if (!running)
            {
                EditorGUILayout.HelpBox("进入播放模式后显示运行状态。", MessageType.Info);
                return;
            }

            // 数据只在 Layout 事件里更新：同一次绘制的 Layout 和 Repaint 必须看到一样的内容，否则 IMGUI 会报错。
            if (Event.current.type == EventType.Layout)
            {
                Refresh();
            }

            var total = 0;

            foreach (var scene in _scenes)
            {
                total += scene.Entities.Count;
            }

            Section("运行时");

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Scene", _scenes.Count.ToString("N0"));
                // 组件也是实体，所以这里包括全部组件，以及 Scene 自己挂组件时用的那个根实体。
                EditorGUILayout.LabelField("实体（含组件）", total.ToString("N0"));
            }

            Section($"Scene（{_scenes.Count}）");

            if (_scenes.Count == 0)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("当前没有 Scene。", EditorStyles.miniLabel);
                }

                return;
            }

            _filter = EditorGUILayout.TextField("筛选类型", _filter) ?? string.Empty;

            foreach (var scene in _scenes)
            {
                DrawScene(scene);
            }
        }

        private void Refresh()
        {
            _scenes.Clear();

            // 遍历期间被销毁的 Scene 位置是 null。
            foreach (var scene in EntitasRuntime.Scenes)
            {
                if (scene != null && !scene.IsDisposed)
                {
                    _scenes.Add(scene);
                }
            }

            // 只有一个 Scene 时直接展开，多个时全部收起，由使用者自己点开。
            if (!_initialized && _scenes.Count > 0)
            {
                _initialized = true;

                if (_scenes.Count == 1)
                {
                    _expanded.Add(_scenes[0].RuntimeId);
                }
            }

            var now = EditorApplication.timeSinceStartup;

            if (now - _lastRefresh < RefreshInterval)
            {
                return;
            }

            _lastRefresh = now;
            _types.Clear();

            foreach (var scene in _scenes)
            {
                if (!_expanded.Contains(scene.RuntimeId))
                {
                    continue;
                }

                _counter.Clear();

                foreach (var entity in scene.Entities)
                {
                    var type = entity.GetType();
                    _counter.TryGetValue(type, out var count);
                    _counter[type] = count + 1;
                }

                var types = new List<KeyValuePair<Type, int>>(_counter);
                types.Sort(static (x, y) => x.Value != y.Value ? y.Value.CompareTo(x.Value) : string.CompareOrdinal(x.Key.FullName, y.Key.FullName));
                _types[scene.RuntimeId] = types;
            }
        }

        private void DrawScene(Scene scene)
        {
            var id = scene.RuntimeId;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var wasExpanded = _expanded.Contains(id);
                var expanded = EditorGUILayout.Foldout(wasExpanded, $"Scene #{id}   ·   {scene.Entities.Count:N0} 个实体", true);

                if (expanded != wasExpanded)
                {
                    if (expanded)
                    {
                        _expanded.Add(id);
                        // 刚展开的还没有统计过，让下一次 Layout 立刻统计。
                        _lastRefresh = 0;
                    }
                    else
                    {
                        _expanded.Remove(id);
                    }
                }

                // 统计结果在下一次 Layout 才有。
                if (expanded && _types.TryGetValue(id, out var types))
                {
                    DrawTypes(id, types);
                }
            }
        }

        private void DrawTypes(long id, List<KeyValuePair<Type, int>> types)
        {
            if (types.Count == 0)
            {
                EditorGUILayout.LabelField("没有实体。", EditorStyles.miniLabel);
                return;
            }

            var showAll = _showAll.Contains(id);
            // 列表已经按数量从多到少排好，第一个就是最多的：条的长度按它的比例画。
            var max = types[0].Value;
            var matched = 0;
            var hiddenTypes = 0;
            var hiddenEntities = 0;

            foreach (var pair in types)
            {
                if (_filter.Length > 0 && pair.Key.FullName.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                if (!showAll && matched >= MaxRows)
                {
                    hiddenTypes++;
                    hiddenEntities += pair.Value;
                    continue;
                }

                matched++;
                DrawRow(pair.Key, pair.Value, max);
            }

            if (matched == 0)
            {
                EditorGUILayout.LabelField($"没有类型名包含「{_filter}」的实体。", EditorStyles.miniLabel);
                return;
            }

            if (hiddenTypes > 0)
            {
                if (GUILayout.Button($"还有 {hiddenTypes:N0} 种类型、{hiddenEntities:N0} 个实体没有列出，点击显示全部", EditorStyles.miniButton))
                {
                    _showAll.Add(id);
                }
            }
            else if (showAll && matched > MaxRows)
            {
                if (GUILayout.Button($"只显示数量最多的 {MaxRows} 种", EditorStyles.miniButton))
                {
                    _showAll.Remove(id);
                }
            }
        }

        // 一行：类型名在左（鼠标停留显示完整名字），数量在右，底下一条表示占比的色条。
        private void DrawRow(Type type, int count, int max)
        {
            var rect = EditorGUILayout.GetControlRect(false, RowHeight);
            var bar = new Rect(rect.x, rect.y + 1f, Mathf.Max(2f, rect.width * count / max), rect.height - 2f);
            EditorGUI.DrawRect(bar, new Color(AccentA.r, AccentA.g, AccentA.b, 0.22f));

            const float countWidth = 80f;
            GUI.Label(new Rect(rect.x + 4f, rect.y, rect.width - countWidth - 8f, rect.height), new GUIContent(type.Name, type.FullName), _name);
            GUI.Label(new Rect(rect.xMax - countWidth - 4f, rect.y, countWidth, rect.height), count.ToString("N0"), _count);
        }

        private void Section(string title)
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField(title, _section);
        }

        private void CreateStyles()
        {
            if (_section != null)
            {
                return;
            }

            _section = new GUIStyle(EditorStyles.boldLabel) { fontSize = 12 };
            _name = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip };
            _count = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleRight };
        }
    }
}
