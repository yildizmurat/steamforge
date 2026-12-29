using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;

namespace SteamForge.UI.Helpers;

/// <summary>
/// Pages are built again from scratch when the state changes. This carries over what the user typed
/// or ticked but has not saved yet, plus the scroll position and the focused text box.
/// </summary>
public static class FormState
{
    private sealed record Field(string Key, object Initial);

    public sealed record Snapshot(
        IReadOnlyDictionary<string, (object Initial, object Current)> Values,
        string? FocusedKey,
        int CaretIndex);

    private static readonly ConditionalWeakTable<Control, Field> Fields = new();
    private static readonly ConditionalWeakTable<Control, object> Revealed = new();

    /// <summary>Scrolls to this control once, after the scroll position of the page was put back.</summary>
    public static void Reveal(Control control) => Revealed.AddOrUpdate(control, control);

    /// <summary>Marks a text box, check box, switch or scroll viewer to be carried over. Its value now counts as the saved one.</summary>
    public static T Track<T>(T control, string key) where T : Control
    {
        Fields.AddOrUpdate(control, new Field(key, Read(control)));
        return control;
    }

    /// <summary>Puts controls back to their saved value, for example after the form was sent.</summary>
    public static void Reset(params Control[] controls)
    {
        foreach (var c in controls)
            if (Fields.TryGetValue(c, out var field)) Write(c, field.Initial);
    }

    public static Snapshot Capture(Control root)
    {
        var values = new Dictionary<string, (object, object)>(StringComparer.Ordinal);
        string? focused = null;
        var caret = 0;
        foreach (var (key, control, field) in Tracked(root))
        {
            values[key] = (field.Initial, Read(control));
            if (control is TextBox { IsFocused: true } box) (focused, caret) = (key, box.CaretIndex);
        }
        return new Snapshot(values, focused, caret);
    }

    /// <summary>A field whose saved value changed in the meantime shows the new saved value.</summary>
    public static void RestoreValues(Control root, Snapshot snapshot)
    {
        // Check boxes first: ticking one may fill in a text box.
        foreach (var (key, control, field) in Tracked(root).Where(t => t.Control is not ScrollViewer).OrderBy(t => t.Control is TextBox))
        {
            if (snapshot.Values.TryGetValue(key, out var v) && v.Initial.Equals(field.Initial) && !v.Current.Equals(Read(control)))
                Write(control, v.Current);
        }
    }

    /// <summary>Needs a finished layout: scrolling and focus have no effect before it.</summary>
    public static void RestoreView(Control root, Snapshot snapshot)
    {
        foreach (var (key, control, _) in Tracked(root))
        {
            if (control is ScrollViewer && snapshot.Values.TryGetValue(key, out var v)) Write(control, v.Current);
            else if (control is TextBox box && key == snapshot.FocusedKey)
            {
                box.Focus();
                box.CaretIndex = Math.Min(snapshot.CaretIndex, (box.Text ?? "").Length);
            }
        }
        root.GetLogicalDescendants().OfType<Control>().FirstOrDefault(c => Revealed.TryGetValue(c, out _))?.BringIntoView();
    }

    private static List<(string Key, Control Control, Field Field)> Tracked(Control root)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var list = new List<(string, Control, Field)>();
        foreach (var control in root.GetLogicalDescendants().OfType<Control>())
        {
            if (!Fields.TryGetValue(control, out var field)) continue;
            var n = seen[field.Key] = seen.GetValueOrDefault(field.Key) + 1;
            list.Add((n == 1 ? field.Key : $"{field.Key}#{n}", control, field));
        }
        return list;
    }

    private static object Read(Control control) => control switch
    {
        TextBox t => t.Text ?? "",
        ToggleButton t => t.IsChecked == true,
        ScrollViewer s => s.Offset,
        _ => throw new NotSupportedException(control.GetType().Name),
    };

    private static void Write(Control control, object value)
    {
        switch (control)
        {
            case TextBox t: t.Text = (string)value; break;
            case ToggleButton t: t.IsChecked = (bool)value; break;
            case ScrollViewer s: s.Offset = (Vector)value; break;
        }
    }
}
