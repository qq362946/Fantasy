using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Fantasy.Assembly;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using static Fantasy.Editor.FantasyEditorGUI;

namespace Fantasy.Editor
{
    /// <summary>
    /// 菜单 Fantasy → 程序集注册：列出项目里引用了 Fantasy 的程序集，每个程序集一个开关。
    /// 打开：在它的 csc.rsp 里定义 FANTASY（开启源生成器）并注册，Client.Start 时自动执行生成的 XXX_AssemblyInitializer；
    /// 关闭：取消注册，并去掉 FANTASY。注册结果保存在 FantasySettings.asset，并自动生成防裁剪的 link.xml。
    ///
    /// 程序集很多时也要流畅：扫描结果和注册状态都缓存起来；点击只改内存，写文件推迟到界面事件之后合并做一次；
    /// 列表只绘制滚动区域里看得见的卡片；协议数等统计在卡片第一次出现时才计算。
    /// </summary>
    public sealed class FantasyAssembliesWindow : EditorWindow
    {
        private const string DefaultSettingsPath = "Assets/Fantasy/Resources/FantasySettings.asset";
        private const string FantasyDefine = "FANTASY";
        private const float CardHeight = 58f;
        private const float SectionHeight = 32f;
        private const float EmptyHeight = 46f;

        private enum Filter { All, Registered, Unregistered }

        /// <summary>引用了 Fantasy 的一个程序集。</summary>
        private sealed class Row
        {
            public string Name;
            public string AsmdefPath;
            public string RspPath;
            /// <summary>源生成器会为它生成的初始化类（按生成器的命名规则算出来，还没编译时也知道）。</summary>
            public string InitializerName;
            /// <summary>已经生成出来的初始化类；生成器没开或还没编译时为 null。</summary>
            public Type Initializer;
            /// <summary>FANTASY 定义在 csc.rsp 以外的地方（Player Settings 的 Scripting Define Symbols），窗口去不掉。</summary>
            public bool GlobalDefine;
            public bool Counted;
            public int Protocols = -1;
            public int Handlers = -1;
        }

        private enum ItemKind { Section, Assembly, Stale, Empty }

        /// <summary>列表里的一项：分组标题、一张卡片或一条空提示。列表按高度依次排下来，只画看得见的部分。</summary>
        private struct Item
        {
            public ItemKind Kind;
            public float Height;
            public string Text;
            public int Count;
            public Row Row;
            public FantasySettings.AssemblyEntry Entry;
        }

        // 扫描结果（Refresh 时更新）
        private readonly List<Row> _rows = new List<Row>();
        private Dictionary<System.Reflection.Assembly, Type> _opCodeRegistrars = new Dictionary<System.Reflection.Assembly, Type>();
        private Dictionary<System.Reflection.Assembly, Type> _handlerRegistrars = new Dictionary<System.Reflection.Assembly, Type>();

        // 注册状态（设置变化时更新）
        private FantasySettings _settings;
        private readonly HashSet<string> _registered = new HashSet<string>();
        private readonly List<FantasySettings.AssemblyEntry> _stale = new List<FantasySettings.AssemblyEntry>();
        private int _registeredCount;

        // 当前显示的列表（搜索、过滤或数据变化时重建）
        private readonly List<Item> _items = new List<Item>();
        private float _itemsHeight;
        private bool _itemsDirty = true;
        private string _search = "";
        private Filter _filter = Filter.All;
        private Vector2 _scroll;

        // 推迟到界面事件之后的写文件
        private bool _saveScheduled;
        private bool _syncGenerators;

        private GUIStyle _name;
        private GUIStyle _meta;
        private GUIStyle _button;
        private GUIStyle _switchLabel;
        private GUIStyle _section;
        private GUIStyle _chip;
        private GUIStyle _intro;
        private GUIStyle _empty;

        [MenuItem("Fantasy/程序集注册", priority = 0)]
        public static void Open()
        {
            var window = GetWindow<FantasyAssembliesWindow>();
            window.titleContent = new GUIContent("Fantasy 程序集");
            window.minSize = new Vector2(480f, 400f);
            window.Show();
        }

        private void OnEnable()
        {
            wantsMouseMove = true;
            Undo.undoRedoPerformed += OnUndoRedo;
            Refresh();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
        }

        // 资源变化时只重读设置：改 asmdef、csc.rsp 会触发重新编译，编译后 OnEnable 会完整扫描一次。
        // 注册本身也会写设置文件和 link.xml，如果这里也重新扫描，每次点击都要等很久。
        private void OnProjectChange() => ReloadSettings();

        // 切回窗口时设置可能在 Inspector 里被改过，只重读设置，不重新扫描程序集。
        private void OnFocus() => ReloadSettings();

        // 撤销 / 重做只改了内存里的设置：写回文件，并让各程序集的生成器开关跟注册状态保持一致。
        private void OnUndoRedo()
        {
            ReloadSettings();
            ScheduleSave(syncGenerators: true);
        }

        #region 扫描

        private void Refresh()
        {
            _rows.Clear();

            var fantasy = typeof(Client).Assembly.GetName().Name;
            var initializers = Concrete<IAssemblyInitializer>().Where(t => t.GetConstructor(Type.EmptyTypes) != null)
                .GroupBy(t => t.Assembly.GetName().Name)
                .ToDictionary(g => g.Key, g => g.First());
            _opCodeRegistrars = Concrete<IOpCodeRegistrar>().GroupBy(t => t.Assembly).ToDictionary(g => g.Key, g => g.First());
            _handlerRegistrars = Concrete<IMessageHandlerRegistrar>().GroupBy(t => t.Assembly).ToDictionary(g => g.Key, g => g.First());
            var rspCache = new Dictionary<string, bool>();

            // 只看会进包的程序集；编辑器和测试程序集不会在运行时注册。
            foreach (var assembly in CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies))
            {
                if (assembly.name == fantasy || assembly.assemblyReferences.All(r => r.name != fantasy))
                {
                    continue;
                }

                var asmdef = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(assembly.name);
                var row = new Row
                {
                    Name = assembly.name,
                    AsmdefPath = asmdef,
                    // asmdef 旁边的 csc.rsp 只作用于这个程序集；Assembly-CSharp 这类预定义程序集共用 Assets/csc.rsp。
                    RspPath = asmdef != null ? Path.Combine(Path.GetDirectoryName(asmdef), "csc.rsp").Replace('\\', '/') : "Assets/csc.rsp",
                    InitializerName = InitializerNameOf(assembly.name),
                };

                initializers.TryGetValue(assembly.name, out row.Initializer);

                if (!rspCache.TryGetValue(row.RspPath, out var rspDefines))
                {
                    rspCache[row.RspPath] = rspDefines = RspDefinesFantasy(RspFile.Read(row.RspPath).Text);
                }

                row.GlobalDefine = !rspDefines && assembly.defines.Contains(FantasyDefine);
                _rows.Add(row);
            }

            _rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            ReloadSettings();
        }

        private static IEnumerable<Type> Concrete<T>()
        {
            return TypeCache.GetTypesDerivedFrom<T>().Where(t => t.IsClass && !t.IsAbstract);
        }

        /// <summary>
        /// 和源生成器的命名规则一致（RoslynExtensions.GetAssemblyName + GeneratorConstants.GeneratedNamespace）。
        /// </summary>
        private static string InitializerNameOf(string assemblyName)
        {
            return $"Fantasy.Generated.{assemblyName.Replace("-", "_").Replace(".", "_")}_AssemblyInitializer";
        }

        /// <summary>
        /// 用生成的注册器数一下这个程序集里有多少协议和消息处理器。卡片第一次显示时才算，结果缓存在 Row 上。
        /// </summary>
        private void CountContent(Row row)
        {
            row.Counted = true;

            if (row.Initializer == null)
            {
                return;
            }

            var assembly = row.Initializer.Assembly;

            try
            {
                if (_opCodeRegistrars.TryGetValue(assembly, out var opCodes))
                {
                    row.Protocols = ((IOpCodeRegistrar)Activator.CreateInstance(opCodes)).OpCodeTypes().Length;
                }

                if (_handlerRegistrars.TryGetValue(assembly, out var handlers))
                {
                    row.Handlers = ((IMessageHandlerRegistrar)Activator.CreateInstance(handlers)).MessageHandlerOpCodes().Length;
                }
            }
            catch (Exception)
            {
                // 只是显示用的统计，失败就不显示。
            }
        }

        #endregion

        #region 注册状态

        /// <summary>
        /// 重新读取设置，更新注册状态的缓存。注册、取消、撤销、切回窗口时调用，不重新扫描程序集。
        /// </summary>
        private void ReloadSettings()
        {
            if (_settings == null)
            {
                var guid = AssetDatabase.FindAssets($"t:{nameof(FantasySettings)}").FirstOrDefault();
                _settings = guid == null ? null : AssetDatabase.LoadAssetAtPath<FantasySettings>(AssetDatabase.GUIDToAssetPath(guid));
            }

            _registered.Clear();
            _stale.Clear();

            if (_settings != null)
            {
                var known = new HashSet<string>(_rows.Select(r => Key(r.Name, r.InitializerName)));
                foreach (var entry in _settings.Entries)
                {
                    var key = Key(entry.assemblyName, entry.initializerType);
                    _registered.Add(key);

                    if (!known.Contains(key))
                    {
                        // 设置里记着、但项目里已经没有这个程序集，或者它不再引用 Fantasy。
                        _stale.Add(entry);
                    }
                }
            }

            _registeredCount = _rows.Count(IsRegistered);
            _itemsDirty = true;
            Repaint();
        }

        private static string Key(string assembly, string initializer) => assembly + "|" + initializer;

        private bool IsRegistered(Row row) => _registered.Contains(Key(row.Name, row.InitializerName));

        private FantasySettings GetOrCreateSettings()
        {
            if (_settings != null)
            {
                return _settings;
            }

            EnsureFolder(Path.GetDirectoryName(DefaultSettingsPath).Replace('\\', '/'));
            _settings = CreateInstance<FantasySettings>();
            AssetDatabase.CreateAsset(_settings, DefaultSettingsPath);
            return _settings;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            var parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        /// <summary>
        /// 注册（同时开启生成器）或取消注册（同时关闭生成器）一批程序集。设置改在内存里，界面马上更新，作为一次撤销操作；
        /// 写设置文件、csc.rsp 和触发编译推迟到界面事件之后。
        /// </summary>
        private void SetRegistered(IReadOnlyCollection<Row> rows, bool registered)
        {
            if (rows.Count == 0)
            {
                return;
            }

            var settings = GetOrCreateSettings();
            var label = rows.Count == 1 ? rows.First().Name : $"{rows.Count} 个程序集";
            Undo.RecordObject(settings, registered ? $"注册 {label}" : $"取消注册 {label}");

            var names = new HashSet<string>(rows.Select(r => r.Name));
            settings.Entries.RemoveAll(e => names.Contains(e.assemblyName));

            if (registered)
            {
                settings.Entries.AddRange(rows.Select(r => new FantasySettings.AssemblyEntry { assemblyName = r.Name, initializerType = r.InitializerName }));
                settings.Entries.Sort((a, b) => string.CompareOrdinal(a.assemblyName, b.assemblyName));
            }

            ReloadSettings();
            ScheduleSave(syncGenerators: true);
        }

        private void Remove(IReadOnlyCollection<FantasySettings.AssemblyEntry> entries)
        {
            Undo.RecordObject(_settings, entries.Count == 1 ? $"移除 {entries.First().assemblyName}" : $"移除 {entries.Count} 个失效注册");
            var remove = new HashSet<FantasySettings.AssemblyEntry>(entries);
            _settings.Entries.RemoveAll(remove.Contains);
            ReloadSettings();
            ScheduleSave(syncGenerators: false);
        }

        /// <summary>
        /// 写文件推迟到这次界面事件结束后统一做一次，连续点很多次也只写一次；不在界面事件里同步导入资源，点击才不会卡。
        /// </summary>
        private void ScheduleSave(bool syncGenerators)
        {
            _syncGenerators |= syncGenerators;

            if (_saveScheduled)
            {
                return;
            }

            _saveScheduled = true;
            EditorApplication.delayCall += () =>
            {
                _saveScheduled = false;
                var sync = _syncGenerators;
                _syncGenerators = false;

                if (_settings == null)
                {
                    return;
                }

                EditorUtility.SetDirty(_settings);
                AssetDatabase.SaveAssetIfDirty(_settings);
                WriteLinkXml(_settings);

                if (sync)
                {
                    SyncGenerators();
                }
            };
        }

        #endregion

        #region 生成器开关（csc.rsp）

        /// <summary>
        /// 让每个 csc.rsp 里的 FANTASY 和注册状态一致：用到它的程序集里有一个注册了就定义，都没注册就去掉。
        /// （Assets/csc.rsp 由 Assembly-CSharp 等预定义程序集共用。）有文件变化时刷新资源，Unity 会重新编译。
        /// 只改动和 FANTASY 有关的文字：其他参数、注释、空行、换行风格、编码和原来的写法都保持不变。
        /// </summary>
        private void SyncGenerators()
        {
            var changed = new List<string>();

            foreach (var group in _rows.GroupBy(r => r.RspPath))
            {
                var wanted = group.Any(IsRegistered);
                var rsp = RspFile.Read(group.Key);
                var has = RspDefinesFantasy(rsp.Text);

                // 全局定义了 FANTASY 时不需要再写 csc.rsp。
                if (wanted == has || (wanted && group.All(r => r.GlobalDefine)))
                {
                    continue;
                }

                rsp.Text = wanted ? AddFantasy(rsp.Text) : RemoveFantasy(rsp.Text);
                rsp.Write();
                changed.Add(group.Key);
            }

            if (changed.Count == 0)
            {
                return;
            }

            AssetDatabase.Refresh();
            Debug.Log($"Fantasy：已更新 {string.Join("、", changed)} 里的 FANTASY 定义，Unity 重新编译后生效。");
        }

        /// <summary>一个 csc.rsp：原样读出全文，写回时保持原来的编码（是否带 BOM）。</summary>
        private sealed class RspFile
        {
            public string Path;
            public string Text = "";
            public bool Bom;

            public static RspFile Read(string path)
            {
                var file = new RspFile { Path = path };

                if (File.Exists(path))
                {
                    var bytes = File.ReadAllBytes(path);
                    file.Bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                    file.Text = new UTF8Encoding(false).GetString(bytes, file.Bom ? 3 : 0, bytes.Length - (file.Bom ? 3 : 0));
                }

                return file;
            }

            public void Write()
            {
                if (Text.Trim().Length == 0)
                {
                    // 去掉 FANTASY 后什么都不剩，说明这个文件只为它而建，连同 .meta 删掉。
                    AssetDatabase.DeleteAsset(Path);
                    return;
                }

                File.WriteAllText(Path, Text, new UTF8Encoding(Bom));
                AssetDatabase.ImportAsset(Path);
            }
        }

        private static bool RspDefinesFantasy(string text)
        {
            return text.Split('\n').Any(line => FindFantasy(line.TrimEnd('\r')) != null);
        }

        /// <summary>
        /// 在末尾追加一行 -define:FANTASY，沿用文件原来的换行符；原来最后一行有没有换行也保持一致。
        /// </summary>
        private static string AddFantasy(string text)
        {
            var define = $"-define:{FantasyDefine}";

            if (text.Length == 0)
            {
                return define + "\n";
            }

            var newline = text.Contains("\r\n") ? "\r\n" : "\n";
            return text.EndsWith("\n") ? text + define + newline : text + newline + define;
        }

        /// <summary>
        /// 去掉 FANTASY：只定义了它的那一行整行删掉（连同它的换行）；和其他符号写在一起时只删它和一个分隔符，
        /// 这一行的其他文字原样保留。
        /// </summary>
        private static string RemoveFantasy(string text)
        {
            var lines = text.Split('\n').ToList();

            for (var i = lines.Count - 1; i >= 0; i--)
            {
                var line = lines[i];
                var body = line.TrimEnd('\r');
                var ending = line.Substring(body.Length);

                while (FindFantasy(body) is { } found)
                {
                    if (found.OnlySymbol)
                    {
                        body = null;
                        break;
                    }

                    body = body.Remove(found.Start, found.Length);
                }

                if (body == null)
                {
                    lines.RemoveAt(i);
                }
                else
                {
                    lines[i] = body + ending;
                }
            }

            return string.Join("\n", lines);
        }

        private sealed class FantasyMatch
        {
            /// <summary>要删掉的文字（FANTASY 本身加上一个相邻的分隔符）的位置和长度。</summary>
            public int Start;
            public int Length;
            /// <summary>这一行只定义了 FANTASY。</summary>
            public bool OnlySymbol;
        }

        /// <summary>
        /// 在一行里找 -define:/ /define: / -d: / /d: 后面的 FANTASY（符号之间用 ; 或 , 分隔）。没有返回 null。
        /// </summary>
        private static FantasyMatch FindFantasy(string line)
        {
            var start = line.Length - line.TrimStart().Length;

            foreach (var prefix in new[] { "-define:", "/define:", "-d:", "/d:" })
            {
                if (string.Compare(line, start, prefix, 0, prefix.Length, StringComparison.OrdinalIgnoreCase) != 0)
                {
                    continue;
                }

                // 把符号和分隔符按位置切开：[符号, 分隔符, 符号, 分隔符, 符号 ...]
                var valueStart = start + prefix.Length;
                var parts = new List<(int Start, int Length, bool Separator)>();
                var tokenStart = valueStart;
                for (var i = valueStart; i <= line.Length; i++)
                {
                    if (i == line.Length || line[i] == ';' || line[i] == ',')
                    {
                        parts.Add((tokenStart, i - tokenStart, false));
                        if (i < line.Length)
                        {
                            parts.Add((i, 1, true));
                        }

                        tokenStart = i + 1;
                    }
                }

                var symbols = parts.Where(p => !p.Separator && line.Substring(p.Start, p.Length).Trim().Length > 0).ToList();
                var index = parts.FindIndex(p => !p.Separator && line.Substring(p.Start, p.Length).Trim() == FantasyDefine);
                if (index < 0)
                {
                    return null;
                }

                if (symbols.Count == 1)
                {
                    return new FantasyMatch { OnlySymbol = true };
                }

                // 优先连同前面的分隔符一起删（FOO;FANTASY → FOO），它在最前面时连同后面的分隔符（FANTASY;FOO → FOO）。
                var token = parts[index];
                if (index > 0)
                {
                    var separator = parts[index - 1];
                    return new FantasyMatch { Start = separator.Start, Length = token.Start + token.Length - separator.Start };
                }

                var next = parts[index + 1];
                return new FantasyMatch { Start = token.Start, Length = next.Start + next.Length - token.Start };
            }

            return null;
        }

        /// <summary>
        /// 初始化类是按名字反射创建的，代码里没有直接引用，IL2CPP 裁剪时会被删掉。
        /// 在设置文件所在的 Resources 文件夹旁边写一个 link.xml 保留它们（放在 Resources 里会被打进包）。
        /// </summary>
        private static void WriteLinkXml(FantasySettings settings)
        {
            var settingsFolder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(settings));
            var path = Path.Combine(Path.GetDirectoryName(settingsFolder), "link.xml").Replace('\\', '/');
            var xml = new StringBuilder();
            xml.AppendLine("<!-- 由菜单 Fantasy → 程序集注册 自动生成，请不要手动修改：IL2CPP 裁剪时保留注册程序集的初始化类。 -->");
            xml.AppendLine("<linker>");

            foreach (var entry in settings.Entries)
            {
                xml.AppendLine($"  <assembly fullname=\"{entry.assemblyName}\">");
                xml.AppendLine($"    <type fullname=\"{entry.initializerType}\" preserve=\"all\" />");
                xml.AppendLine("  </assembly>");
            }

            xml.AppendLine("</linker>");
            var content = xml.ToString();

            // 内容没变就不写，避免触发不必要的导入。
            if (File.Exists(path) && File.ReadAllText(path) == content)
            {
                return;
            }

            File.WriteAllText(path, content);
            AssetDatabase.ImportAsset(path);
        }

        #endregion

        #region 列表

        private bool Match(string name)
        {
            var filter = _search.Trim();
            return filter.Length == 0 || name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>当前搜索和过滤条件下显示的程序集（批量操作也作用于它们）。</summary>
        private List<Row> VisibleRows()
        {
            return _rows.Where(r => Match(r.Name) && (_filter == Filter.All || IsRegistered(r) == (_filter == Filter.Registered))).ToList();
        }

        private void RebuildItems()
        {
            _itemsDirty = false;
            _items.Clear();

            var rows = VisibleRows();
            AddSection("程序集", rows.Count);
            if (rows.Count == 0)
            {
                _items.Add(new Item
                {
                    Kind = ItemKind.Empty, Height = EmptyHeight,
                    Text = _rows.Count == 0
                        ? "还没有程序集引用 Fantasy-Next.Unity。\n在 asmdef 的 Assembly Definition References 里加上 Fantasy-Next.Unity，它就会出现在这里。"
                        : "没有符合条件的程序集。",
                });
            }

            _items.AddRange(rows.Select(r => new Item { Kind = ItemKind.Assembly, Height = CardHeight, Row = r }));

            // 失效的注册和开关无关，只在"全部"里显示。
            var stale = _filter == Filter.All ? _stale.Where(e => Match(e.assemblyName)).ToList() : new List<FantasySettings.AssemblyEntry>();
            if (stale.Count > 0)
            {
                AddSection("已失效的注册", stale.Count);
                _items.AddRange(stale.Select(e => new Item { Kind = ItemKind.Stale, Height = CardHeight, Entry = e }));
            }

            _itemsHeight = _items.Sum(i => i.Height) + 8f;
        }

        private void AddSection(string title, int count)
        {
            _items.Add(new Item { Kind = ItemKind.Section, Height = SectionHeight, Text = title, Count = count });
        }

        #endregion

        #region 界面

        private void OnGUI()
        {
            CreateStyles();

            if (Event.current.type == EventType.MouseMove)
            {
                Repaint();
            }

            FantasyEditorGUI.DrawBanner("Assembly Registry", $"{_registeredCount} / {_rows.Count} REGISTERED", _registeredCount > 0 ? Green : Grey);

            GUILayout.Space(2f);
            GUILayout.Label("打开开关即注册：自动开启源生成器（在程序集的 csc.rsp 里定义 FANTASY），Client.Start() 时执行生成的 XXX_AssemblyInitializer，协议和消息处理器随之生效。关闭开关则取消注册并关闭生成器。", _intro);
            GUILayout.Space(4f);
            DrawToolbar();

            if (_itemsDirty)
            {
                RebuildItems();
            }

            DrawList(GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)));
            DrawFooter();
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var unregistered = _rows.Count - _registeredCount;
                var filter = (Filter)GUILayout.Toolbar((int)_filter, new[]
                {
                    $"全部 {_rows.Count}", $"已注册 {_registeredCount}", $"未注册 {unregistered}",
                }, EditorStyles.toolbarButton, GUILayout.Width(220f));

                var search = GUILayout.TextField(_search, EditorStyles.toolbarSearchField, GUILayout.MinWidth(80f));

                if (filter != _filter || search != _search)
                {
                    _filter = filter;
                    _search = search;
                    _itemsDirty = true;
                }

                // 批量操作只作用于当前列表里显示的程序集。确认框推迟到这次绘制结束后再弹，避免打断布局。
                if (GUILayout.Button("全部注册", EditorStyles.toolbarButton, GUILayout.Width(60f)))
                {
                    EditorApplication.delayCall += () => RegisterVisible(true);
                }

                if (GUILayout.Button("全部取消", EditorStyles.toolbarButton, GUILayout.Width(60f)))
                {
                    EditorApplication.delayCall += () => RegisterVisible(false);
                }

                if (GUILayout.Button("刷新", EditorStyles.toolbarButton, GUILayout.Width(40f)))
                {
                    Refresh();
                }
            }
        }

        private void RegisterVisible(bool registered)
        {
            var rows = VisibleRows().Where(r => IsRegistered(r) != registered).ToList();
            if (rows.Count == 0)
            {
                return;
            }

            var question = registered
                ? $"注册当前列表里 {rows.Count} 个未注册的程序集？会同时开启它们的源生成器。"
                : $"取消注册当前列表里 {rows.Count} 个程序集？会同时关闭它们的源生成器。";
            if (EditorUtility.DisplayDialog("Fantasy", question, registered ? "注册" : "取消注册", registered ? "取消" : "保留"))
            {
                SetRegistered(rows, registered);
            }
        }

        /// <summary>
        /// 列表区域：所有项按高度排在一个滚动视图里，但只绘制和可见区域相交的那些。
        /// </summary>
        private void DrawList(Rect area)
        {
            var showScrollbar = _itemsHeight > area.height;
            var view = new Rect(0f, 0f, area.width - (showScrollbar ? 14f : 0f), _itemsHeight);
            _scroll = GUI.BeginScrollView(area, _scroll, view, false, false);

            var top = _scroll.y;
            var bottom = _scroll.y + area.height;
            var y = 0f;

            foreach (var item in _items)
            {
                if (y > bottom)
                {
                    break;
                }

                if (y + item.Height >= top)
                {
                    var rect = new Rect(0f, y, view.width, item.Height);
                    switch (item.Kind)
                    {
                        case ItemKind.Section: DrawSection(rect, item.Text, item.Count); break;
                        case ItemKind.Empty: DrawEmpty(rect, item.Text); break;
                        case ItemKind.Assembly: DrawAssemblyCard(rect, item.Row); break;
                        case ItemKind.Stale: DrawStaleCard(rect, item.Entry); break;
                    }
                }

                y += item.Height;
            }

            GUI.EndScrollView();
        }

        private void DrawSection(Rect rect, string title, int count)
        {
            rect = new Rect(rect.x + 10f, rect.y + 10f, rect.width - 20f, 20f);
            var size = _section.CalcSize(new GUIContent(title));
            GUI.Label(new Rect(rect.x, rect.y, size.x, rect.height), title, _section);

            var chipText = count.ToString();
            var chipSize = _chip.CalcSize(new GUIContent(chipText));
            var chip = new Rect(rect.x + size.x + 6f, rect.y + 2f, Mathf.Max(20f, chipSize.x + 10f), 16f);
            DrawRounded(chip, CardHover, 8f);
            GUI.Label(chip, chipText, _chip);

            // "已失效"这一组可以一次清掉。
            if (title == "已失效的注册" && _stale.Count > 1)
            {
                var clear = new Rect(rect.xMax - 70f, rect.y, 70f, 18f);
                if (GUI.Button(clear, "全部移除", EditorStyles.miniButton))
                {
                    Remove(_stale.Where(e => Match(e.assemblyName)).ToList());
                }
            }
        }

        private void DrawEmpty(Rect rect, string text)
        {
            var card = Card(rect);
            GUI.Label(new Rect(card.x + 14f, card.y, card.width - 28f, card.height), text, _empty);
        }

        /// <summary>画一张卡片的底色（鼠标悬停时略亮），返回卡片区域。</summary>
        private static Rect Card(Rect rect)
        {
            var card = new Rect(rect.x + 8f, rect.y, rect.width - 16f, rect.height - 6f);
            DrawRounded(card, card.Contains(Event.current.mousePosition) ? CardHover : CardBackground, 6f);
            return card;
        }

        private static Rect CardButton(Rect card) => new Rect(card.xMax - 112f, card.y + (card.height - 28f) * 0.5f, 100f, 28f);

        private void DrawAssemblyCard(Rect rect, Row row)
        {
            if (!row.Counted)
            {
                CountContent(row);
            }

            var registered = IsRegistered(row);
            // 已注册但还没生成出初始化类：刚打开生成器，等编译；编译过了还没有，说明生成器没为它生成代码。
            var waiting = registered && row.Initializer == null;
            var card = Card(rect);
            DrawStripe(card, waiting ? Yellow : registered ? Green : Grey);

            var button = CardButton(card);
            var info = new Rect(card.x + 18f, card.y, button.x - card.x - 24f, card.height);
            GUI.Label(new Rect(info.x, card.y + 8f, info.width, 20f), row.Name, _name);
            GUI.Label(new Rect(info.x, card.y + 29f, info.width, 16f), Describe(row, registered, waiting), _meta);
            ClickToPing(info, row.AsmdefPath);

            // 开关：打开就是注册（同时开启生成器），再点一次取消。状态改在内存里，这一帧就能看到。
            if (Switch(button, registered))
            {
                SetRegistered(new[] { row }, !registered);
            }
        }

        private static string Describe(Row row, bool registered, bool waiting)
        {
            var location = row.AsmdefPath ?? "预定义程序集";

            if (waiting)
            {
                return EditorApplication.isCompiling
                    ? $"正在编译，生成注册代码后生效  ·  {location}"
                    : $"已注册，但还没有生成注册代码：等待编译，或检查是否标记了 DisableSourceGenerator  ·  {location}";
            }

            if (!registered)
            {
                return row.GlobalDefine
                    ? $"未注册  ·  FANTASY 定义在 Player Settings 里，生成器仍会运行  ·  {location}"
                    : $"未注册  ·  {location}";
            }

            var meta = new List<string>();
            if (row.Protocols >= 0) meta.Add($"{row.Protocols} 个协议");
            if (row.Handlers >= 0) meta.Add($"{row.Handlers} 个消息处理器");
            meta.Add(location);
            return string.Join("  ·  ", meta);
        }

        private void DrawStaleCard(Rect rect, FantasySettings.AssemblyEntry entry)
        {
            var card = Card(rect);
            DrawStripe(card, Red);

            var button = CardButton(card);
            var width = button.x - card.x - 42f;
            GUI.Label(new Rect(card.x + 18f, card.y + 8f, width, 20f), entry.assemblyName, _name);
            GUI.Label(new Rect(card.x + 18f, card.y + 29f, width, 16f), "项目里找不到这个程序集，或它不再引用 Fantasy；启动时会跳过并报错", _meta);

            if (PillButton(button, "移除", Red, filled: button.Contains(Event.current.mousePosition)))
            {
                Remove(new[] { entry });
            }
        }

        private void DrawFooter()
        {
            var rect = GUILayoutUtility.GetRect(0f, 30f, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), new Color(0f, 0f, 0f, 0.25f));

            var path = _settings != null ? AssetDatabase.GetAssetPath(_settings) : $"{DefaultSettingsPath}（第一次注册时创建）";
            GUI.Label(new Rect(rect.x + 10f, rect.y + 7f, rect.width - 90f, 18f), $"设置：{path}", _meta);

            if (_settings != null && GUI.Button(new Rect(rect.xMax - 72f, rect.y + 6f, 62f, 18f), "选中", EditorStyles.miniButton))
            {
                Selection.activeObject = _settings;
                EditorGUIUtility.PingObject(_settings);
            }
        }

        private static void DrawStripe(Rect card, Color color)
        {
            DrawRounded(new Rect(card.x, card.y + 8f, 3f, card.height - 16f), color, 1.5f);
        }

        private static void ClickToPing(Rect rect, string assetPath)
        {
            if (assetPath == null)
            {
                return;
            }

            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
            {
                EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(assetPath));
                Event.current.Use();
            }
        }

        /// <summary>
        /// 圆角胶囊按钮。filled 为实心（白字），否则是描边（彩色字）。
        /// </summary>
        private bool PillButton(Rect rect, string text, Color color, bool filled)
        {
            DrawRounded(rect, color, 14f);
            if (!filled)
            {
                DrawRounded(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width - 3f, rect.height - 3f), EditorGUIUtility.isProSkin ? new Color(0.22f, 0.22f, 0.22f) : new Color(0.85f, 0.85f, 0.85f), 12.5f);
            }

            _button.normal.textColor = filled ? Color.white : color;
            GUI.Label(rect, text, _button);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);

            // 点击交给 Unity 的按钮控件处理（按下、抬起都在按钮上才算一次点击），外观是上面自己画的。
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        /// <summary>
        /// 开关：左边是"已注册 / 未注册"文字，右边是滑动开关。整块区域都可以点。
        /// </summary>
        private bool Switch(Rect rect, bool on)
        {
            var track = new Rect(rect.xMax - 44f, rect.y + (rect.height - 22f) * 0.5f, 40f, 22f);
            var hover = rect.Contains(Event.current.mousePosition);

            var off = EditorGUIUtility.isProSkin ? new Color(0.36f, 0.36f, 0.38f) : new Color(0.72f, 0.72f, 0.74f);
            var trackColor = on ? Green : off;
            if (hover)
            {
                trackColor = Color.Lerp(trackColor, Color.white, 0.12f);
            }

            DrawRounded(track, trackColor, 11f);
            var knob = new Rect(on ? track.xMax - 20f : track.x + 2f, track.y + 2f, 18f, 18f);
            DrawRounded(knob, Color.white, 9f);

            _switchLabel.normal.textColor = on ? Green : MutedText;
            GUI.Label(new Rect(rect.x, rect.y, track.x - rect.x - 6f, rect.height), on ? "已注册" : "未注册", _switchLabel);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);

            return GUI.Button(rect, new GUIContent("", on ? "点击取消注册（同时关闭源生成器）" : "点击注册（同时开启源生成器）"), GUIStyle.none);
        }

        private void CreateStyles()
        {
            if (_name != null)
            {
                return;
            }

            _name = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };
            _meta = new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip };
            _meta.normal.textColor = MutedText;
            _button = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 12 };
            _switchLabel = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleRight, fontSize = 12 };
            _section = new GUIStyle(EditorStyles.boldLabel) { fontSize = 12 };
            _chip = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter };
            _chip.normal.textColor = MutedText;
            _intro = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { fontSize = 11, padding = new RectOffset(10, 10, 0, 0) };
            _intro.normal.textColor = MutedText;
            _empty = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { alignment = TextAnchor.MiddleLeft };
            _empty.normal.textColor = MutedText;
        }

        #endregion
    }
}
