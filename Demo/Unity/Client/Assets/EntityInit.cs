using System;
using System.Collections.Generic;
using System.Text;
using Fantasy;
using UnityEngine;

/// <summary>
/// 实体系统演示入口（挂在 Assets/Scenes/EntityExamples 场景里）。
/// 运行 EntityExamples 里的例子；屏幕上可以单独运行某个例子，并看到每一步的输出。
/// 不需要服务器，也不需要 Client.Start：直接进入播放模式即可。网络的演示在另一个场景 NetworkExamples 里，入口是 NetworkInit。
/// </summary>
public class EntityInit : MonoBehaviour
{
    private enum State { Waiting, Passed, Failed }

    [SerializeField] private bool runAllOnStart = true;
    // WebGL 没有系统字体可以补字，中文要用这里指定的字体（在 Inspector 里拖进来）。
    [SerializeField] private Font font;

    private readonly List<State> _states = new List<State>();
    private readonly List<string> _log = new List<string>();
    private Vector2 _logScroll;
    private Vector2 _listScroll;

    private void Start()
    {
        EntityExamples.Output = Write;

        for (var i = 0; i < EntityExamples.All.Count; i++)
        {
            _states.Add(State.Waiting);
        }

        Write($"实体系统演示，共 {EntityExamples.All.Count} 个例子。");

        if (runAllOnStart)
        {
            RunAll();
        }
    }

    private void RunAll()
    {
        var failed = 0;

        for (var i = 0; i < EntityExamples.All.Count; i++)
        {
            if (!RunOne(i))
            {
                failed++;
            }
        }

        Write("");
        Write(failed == 0 ? "全部例子通过。" : $"有 {failed} 个例子失败。");
    }

    // 实体的例子都是同步的：调用返回时已经跑完，不需要等待。
    private bool RunOne(int index)
    {
        var example = EntityExamples.All[index];
        Write("");
        Write($"━━━━ 例子 {index + 1}：{example.Name} ━━━━");
        Write($"说明：{example.Description}");

        try
        {
            EntityExamples.Run(example);
            _states[index] = State.Passed;
            Write("结果：✔ 通过");
            return true;
        }
        catch (Exception e)
        {
            _states[index] = State.Failed;
            Write($"结果：✘ 失败，{e.Message}");
            return false;
        }
    }

    private void Write(string line)
    {
        _log.Add(line);
        _logScroll.y = float.MaxValue;

        if (line.Length > 0)
        {
            Debug.Log(line);
        }
    }

    #region 界面

    private GUIStyle _wrap;

    private void OnGUI()
    {
        if (font != null)
        {
            GUI.skin.font = font;
        }

        // 按 720p 设计，高分屏上等比放大。
        var scale = Mathf.Max(1f, Screen.height / 720f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        var width = Screen.width / scale;
        var height = Screen.height / scale;
        _wrap ??= new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true };

        GUILayout.BeginArea(new Rect(10, 10, width - 20, height - 20));
        GUILayout.Label("<b>Fantasy.Next.Unity.Entitas</b>  ·  实体系统演示（不需要服务器）", _wrap);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("运行全部例子", GUILayout.Width(140)))
        {
            for (var i = 0; i < _states.Count; i++)
            {
                _states[i] = State.Waiting;
            }

            RunAll();
        }

        if (GUILayout.Button("清空输出", GUILayout.Width(100)))
        {
            _log.Clear();
        }

        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();

        // 左侧：例子列表，点击单独运行。
        _listScroll = GUILayout.BeginScrollView(_listScroll, GUI.skin.box, GUILayout.Width(Mathf.Min(320, width * 0.4f)));
        for (var i = 0; i < EntityExamples.All.Count; i++)
        {
            if (GUILayout.Button($"{Mark(_states[i])}  {i + 1}. {EntityExamples.All[i].Name}", GUI.skin.button))
            {
                RunOne(i);
            }
        }

        GUILayout.EndScrollView();

        // 右侧：输出。
        _logScroll = GUILayout.BeginScrollView(_logScroll, GUI.skin.box);
        var text = new StringBuilder();
        foreach (var line in _log)
        {
            text.AppendLine(Colorize(line));
        }

        GUILayout.Label(text.ToString(), _wrap);
        GUILayout.EndScrollView();

        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private static string Mark(State state)
    {
        switch (state)
        {
            case State.Passed: return "✔";
            case State.Failed: return "✘";
            default: return "·";
        }
    }

    private static string Colorize(string line)
    {
        if (line.StartsWith("结果：✔") || line.StartsWith("全部例子通过"))
        {
            return $"<color=#5fd38d>{line}</color>";
        }

        if (line.StartsWith("结果：✘") || line.StartsWith("有 "))
        {
            return $"<color=#f26b6b>{line}</color>";
        }

        return line.StartsWith("━━━━") ? $"<b>{line}</b>" : line;
    }

    #endregion
}
