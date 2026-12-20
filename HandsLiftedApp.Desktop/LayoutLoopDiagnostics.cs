#if DEBUG
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Serilog;

namespace HandsLiftedApp.Desktop;

/// <summary>
/// Debug-only: when the app dies with Avalonia's "Infinite layout loop detected", the exception's stack says nothing
/// about WHICH controls kept invalidating layout. At that moment the window's layout manager still holds them in its
/// measure/arrange queues, so log those. Best effort (reads Avalonia internals by reflection, never throws).
/// </summary>
internal static class LayoutLoopDiagnostics
{
    private const int MaxControlsPerQueue = 40;

    public static void LogIfLayoutLoop(Exception e)
    {
        if (e is not InvalidOperationException ||
            e.Message.IndexOf("layout loop", StringComparison.OrdinalIgnoreCase) < 0)
            return;

        try
        {
            var windows = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows;
            if (windows == null || windows.Count == 0)
            {
                Log.Error("Layout loop diagnostics: no windows available");
                return;
            }

            foreach (var window in windows)
            {
                var manager = FindLayoutManager(window);
                if (manager == null) continue;

                var sb = new StringBuilder();
                sb.Append("Layout loop diagnostics for ").Append(Describe(window))
                  .Append(" (RenderScaling ").Append(window.RenderScaling).AppendLine(")");
                foreach (var field in manager.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    var value = field.GetValue(manager);
                    if (value == null) continue;
                    if (field.Name.Contains("toMeasure", StringComparison.OrdinalIgnoreCase) ||
                        field.Name.Contains("toArrange", StringComparison.OrdinalIgnoreCase))
                        DumpQueue(sb, field.Name, value);
                }
                Log.Error("{LayoutLoopDiagnostics}", sb.ToString());
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Layout loop diagnostics failed");
        }
    }

    // ILayoutRoot is internal in Avalonia 12 and TopLevel implements it (possibly explicitly): look the manager up by name.
    private static object? FindLayoutManager(Window window)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        for (var t = window.GetType(); t != null; t = t.BaseType)
        {
            foreach (var p in t.GetProperties(all))
                if (p.GetIndexParameters().Length == 0 && p.Name.EndsWith("LayoutManager", StringComparison.Ordinal))
                    return p.GetValue(window);
            foreach (var f in t.GetFields(all))
                if (f.Name.Contains("layoutManager", StringComparison.OrdinalIgnoreCase))
                    return f.GetValue(window);
        }
        return null;
    }

    private static void DumpQueue(StringBuilder sb, string name, object queue)
    {
        // Avalonia's LayoutQueue keeps its entries in a dictionary/list field; take whichever enumerable holds controls.
        var items = new System.Collections.Generic.List<Layoutable>();
        foreach (var f in queue.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
        {
            var v = f.GetValue(queue);
            if (v is string || v is not IEnumerable seq) continue;
            foreach (var entry in seq)
            {
                if (entry is Layoutable l) { items.Add(l); continue; }
                var key = entry?.GetType().GetProperty("Key")?.GetValue(entry) as Layoutable;
                if (key != null) items.Add(key);
            }
            if (items.Count > 0) break;
        }

        sb.Append("  ").Append(name).Append(": ").Append(items.Count).AppendLine(" control(s) pending");
        foreach (var l in items.Take(MaxControlsPerQueue))
            sb.Append("    ").AppendLine(Describe(l));
    }

    private static string Describe(Layoutable l)
    {
        var chain = string.Join(" < ", l.GetVisualAncestors().Take(4).Select(a => a.GetType().Name));
        return $"{l.GetType().Name}{(string.IsNullOrEmpty(l.Name) ? "" : " #" + l.Name)} bounds={l.Bounds} desired={l.DesiredSize} " +
               $"measureValid={l.IsMeasureValid} arrangeValid={l.IsArrangeValid} [{chain}]";
    }
}
#endif
