using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Reactive.Disposables;
using System.Threading;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.SlideTheme;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>
    /// Undo history for the slide theme designer window.
    ///
    /// Themes are the app-wide library: every theme is its own file, written (debounced) when it changes, created
    /// when a theme is added to the collection and deleted when one is removed. This recorder watches that
    /// collection and every theme in it:
    ///  - a change to a theme's settings becomes one before/after step (compared on the theme's whole saved state,
    ///    so sliders and typing merge while the pauses are short);
    ///  - adding a theme (new, duplicate, import) and removing one are steps too. Undoing a removal puts the theme
    ///    back with the same Id, so everything that referred to it (songs, scripture, defaults) points at it again.
    ///
    /// Undo writes back through the themes themselves, so the library saves, renames and deletes the files as it
    /// would for any edit. Not recorded: changes while an undo/redo is running, on another thread, or made by another
    /// history (<see cref="ExternalThemeEdit"/>), though what those leave behind is what later edits compare with.
    /// </summary>
    public sealed class ThemeEditRecorder : IDisposable
    {
        private readonly UndoStack _stack;
        private readonly ObservableCollection<BaseSlideTheme> _themes;
        private readonly int _ownerThread = Environment.CurrentManagedThreadId;
        private readonly Dictionary<Guid, ThemeSnapshot> _last = new();
        private readonly Dictionary<BaseSlideTheme, PropertyChangedEventHandler> _hooked = new();

        public ThemeEditRecorder(UndoStack stack, ObservableCollection<BaseSlideTheme> themes)
        {
            _stack = stack;
            _themes = themes;
            _themes.CollectionChanged += OnThemesChanged;
            Resync();
        }

        public void Dispose()
        {
            _themes.CollectionChanged -= OnThemesChanged;
            foreach (var (theme, handler) in _hooked) theme.PropertyChanged -= handler;
            _hooked.Clear();
            _last.Clear();
        }

        private void Resync()
        {
            foreach (var (theme, handler) in _hooked.ToList())
            {
                if (_themes.Contains(theme)) continue;
                theme.PropertyChanged -= handler;
                _hooked.Remove(theme);
            }

            _last.Clear();
            foreach (var theme in _themes)
            {
                Hook(theme);
                _last[theme.Id] = ThemeSnapshot.Of(theme);
            }
        }

        private void Hook(BaseSlideTheme theme)
        {
            if (_hooked.ContainsKey(theme)) return;
            PropertyChangedEventHandler handler = (_, e) => OnThemeChanged(theme, e.PropertyName);
            theme.PropertyChanged += handler;
            _hooked[theme] = handler;
        }

        // ---------------- collection: add / remove ----------------

        private void OnThemesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                // the library was re-initialised (another themes folder): the old history no longer fits
                Resync();
                _stack.Clear();
                return;
            }

            var record = !_stack.IsApplying && !ExternalThemeEdit.IsActive
                         && Environment.CurrentManagedThreadId == _ownerThread;
            var steps = new List<IUndoableAction>();

            if (e.OldItems != null)
            {
                var index = e.OldStartingIndex;
                foreach (BaseSlideTheme removed in e.OldItems)
                {
                    if (_hooked.Remove(removed, out var handler)) removed.PropertyChanged -= handler;
                    // the last state we saw is the one the theme had when it was deleted
                    if (record && _last.TryGetValue(removed.Id, out var snapshot))
                        steps.Add(new ThemeStructureAction(_themes, snapshot, index, add: false, "Delete Theme"));
                    _last.Remove(removed.Id);
                    index++;
                }
            }

            if (e.NewItems != null)
            {
                var index = e.NewStartingIndex;
                foreach (BaseSlideTheme added in e.NewItems)
                {
                    Hook(added);
                    var snapshot = ThemeSnapshot.Of(added);
                    _last[added.Id] = snapshot;
                    if (record)
                        steps.Add(new ThemeStructureAction(_themes, snapshot, index, add: true, "Add Theme"));
                    index++;
                }
            }

            foreach (var step in steps) _stack.Record(step);
        }

        // ---------------- a theme's own settings ----------------

        private void OnThemeChanged(BaseSlideTheme theme, string? propertyName)
        {
            if (_stack.IsApplying) return;

            // Derived views of other settings (Calculated*, LineHeight) are recalculated asynchronously, possibly
            // on another thread, and never carry a change of their own; reacting to them could only mis-time the
            // comparison below.
            if (propertyName != null
                && (propertyName.StartsWith("Calculated", StringComparison.Ordinal)
                    || propertyName == nameof(BaseSlideTheme.LineHeight)))
                return;

            if (ExternalThemeEdit.IsActive)
            {
                _last[theme.Id] = ThemeSnapshot.Of(theme);
                return;
            }

            if (_batchDepth > 0) _changedInBatch.Add(theme);
            else Flush(theme, null);
        }

        // only the themes a batch touched are compared at its end: a snapshot is not cheap, and there may be many themes
        private readonly HashSet<BaseSlideTheme> _changedInBatch = new();
        private int _batchDepth;
        private string? _batchDescription;

        /// <summary>
        /// Everything changed inside the returned scope becomes ONE step per theme changed, with the given description
        /// (null: named after what changed).
        /// </summary>
        public IDisposable BeginBatch(string? description)
        {
            if (_batchDepth == 0) _batchDescription = description;
            _batchDepth++;
            return Disposable.Create(() =>
            {
                if (--_batchDepth > 0) return;
                var d = _batchDescription;
                _batchDescription = null;
                var changed = _themes.Where(_changedInBatch.Contains).ToList();
                _changedInBatch.Clear();
                if (_stack.IsApplying) return;
                foreach (var theme in changed) Flush(theme, d);
            });
        }

        private void Flush(BaseSlideTheme theme, string? forcedDescription)
        {
            var now = ThemeSnapshot.Of(theme);
            _last.TryGetValue(theme.Id, out var old);
            _last[theme.Id] = now;
            if (old == null || old.Equals(now)) return;
            if (Environment.CurrentManagedThreadId != _ownerThread) return;

            var (description, layoutTarget) = Label(old, now);
            _stack.Record(new ThemeEditAction(_themes, theme.Id, old, now, forcedDescription ?? description,
                layoutTarget, snapshot => _last[theme.Id] = snapshot));
        }

        // Named by what actually differs between the two states, not by which change notification happened to
        // arrive first (a derived property such as LineHeight can notify before the real one).
        private static readonly (string Label, string[] Properties)[] Groups =
        {
            ("Rename Theme", new[] { nameof(BaseSlideTheme.Name) }),
            ("Move Theme", new[] { nameof(BaseSlideTheme.Type) }),
            ("Change Font", new[]
            {
                nameof(BaseSlideTheme.FontFamilyAsText), nameof(BaseSlideTheme.FontWeight),
                nameof(BaseSlideTheme.FontStyle), nameof(BaseSlideTheme.FontSize),
                nameof(BaseSlideTheme.TitleFontSize), nameof(BaseSlideTheme.CopyrightFontSize),
                nameof(BaseSlideTheme.LineHeightEm),
            }),
            ("Change Colour", new[]
            {
                nameof(BaseSlideTheme.TextArgb), nameof(BaseSlideTheme.BackgroundArgb),
                nameof(BaseSlideTheme.DropShadowArgb),
            }),
            ("Change Alignment", new[]
            {
                nameof(BaseSlideTheme.TextAlignment), nameof(BaseSlideTheme.TitleTextAlignment),
                nameof(BaseSlideTheme.CopyrightTextAlignment), nameof(BaseSlideTheme.TitleVerticalAlignment),
            }),
            ("Change Background", new[]
            {
                nameof(BaseSlideTheme.BackgroundMode), nameof(BaseSlideTheme.BackgroundGraphicFilePath),
                nameof(BaseSlideTheme.DefaultMotionBackgroundVideoPath), nameof(BaseSlideTheme.BackgroundOpacity),
                nameof(BaseSlideTheme.MotionBackgroundSpeed),
            }),
            ("Change Shadow", new[]
            {
                nameof(BaseSlideTheme.DropShadowEnabled), nameof(BaseSlideTheme.DropShadowOffsetX),
                nameof(BaseSlideTheme.DropShadowOffsetY), nameof(BaseSlideTheme.DropShadowBlurRadius),
            }),
            ("Change Autofit", new[]
            {
                nameof(BaseSlideTheme.AutofitEnabled), nameof(BaseSlideTheme.AutofitMinFontSizeRatio),
                nameof(BaseSlideTheme.ScriptureMaxShrinkRatio),
            }),
        };

        // LayoutTarget says which boxes of which layout a step changed (null when it changed no layout), so that edits
        // of different boxes don't merge.
        private static (string Description, string? LayoutTarget) Label(ThemeSnapshot before, ThemeSnapshot after)
        {
            var labels = Groups
                .Where(g => g.Properties.Any(p => !Equals(Read(before.Template, p), Read(after.Template, p))))
                .Select(g => g.Label)
                .ToList();
            var flat = labels.Count == 1 ? labels[0] : "Edit Theme";
            if (before.LayoutsXml == after.LayoutsXml) return (flat, null);

            // A layout that was not saved before is compared with what the editor showed in its place, so that the edit
            // which saved it is named, and merges, like any other edit of that box.
            var changed = before.Template.LayoutSlides().Zip(after.Template.LayoutSlides(), (b, a) => (
                    b.Kind,
                    Before: b.Slide != null ? SlideSnapshot.Of(b.Slide)
                        : a.Slide != null ? SlideSnapshot.Of(ThemeLayoutDrafts.Pristine(before.Template, b.Kind))
                        : null,
                    After: a.Slide == null ? null : SlideSnapshot.Of(a.Slide)))
                .Where(l => !Equals(l.Before, l.After))
                .ToList();

            var target = string.Join(";", changed.Select(l =>
                l.Before != null && l.After != null
                    ? $"{l.Kind}:{SlideSnapshot.ChangedElements(l.Before, l.After)}"
                    : $"{l.Kind}"));

            if (labels.Count > 0) return ("Edit Theme", target);

            var description = changed is [{ Before: { } from, After: { } to }]
                ? SlideSnapshot.Describe(from, to)
                : "Edit Layout";
            return (description == "Edit Slide" ? "Edit Layout" : description, target);
        }

        private static object? Read(BaseSlideTheme theme, string property) => property switch
        {
            nameof(BaseSlideTheme.FontWeight) => (int)theme.FontWeight, // a wrapper type without value equality
            _ => typeof(BaseSlideTheme).GetProperty(property)!.GetValue(theme),
        };
    }

    /// <summary>A change to one theme's settings.</summary>
    internal sealed class ThemeEditAction : IUndoableAction
    {
        private readonly ObservableCollection<BaseSlideTheme> _themes;
        private readonly Guid _id;
        private readonly ThemeSnapshot _before;
        private ThemeSnapshot _after;
        private readonly Action<ThemeSnapshot> _resync;
        private readonly string? _layoutTarget;

        public ThemeEditAction(ObservableCollection<BaseSlideTheme> themes, Guid id, ThemeSnapshot before,
            ThemeSnapshot after, string description, string? layoutTarget, Action<ThemeSnapshot> resync)
        {
            _layoutTarget = layoutTarget;
            _themes = themes;
            _id = id;
            _before = before;
            _after = after;
            Description = description;
            _resync = resync;
        }

        public string Description { get; private set; }

        public void Do() => Write(_after);
        public void Undo() => Write(_before);

        private void Write(ThemeSnapshot snapshot)
        {
            // removed from another history (the design gallery): there is nothing to write to
            var theme = _themes.FirstOrDefault(t => t.Id == _id);
            if (theme == null) return;

            var source = snapshot.Template;
            // A step that did not move the theme leaves it where it is now: it may have been moved from another
            // history since.
            if (_before.Template.Type == _after.Template.Type && source.Type != theme.Type)
            {
                source = new BaseSlideTheme();
                source.CopyFrom(snapshot.Template);
                source.Type = theme.Type;
            }

            theme.CopyFrom(source);
            // the writes above raised change events; tell the recorder what the theme looks like now
            _resync(ThemeSnapshot.Of(theme));
        }

        public bool TryMerge(IUndoableAction next)
        {
            if (next is not ThemeEditAction n || n._id != _id || n._layoutTarget != _layoutTarget) return false;

            // Layout edits merge as the custom slide editor's do (a resize alternates between "move" and "resize");
            // a theme's own settings merge with the same kind of change.
            var geometry = _layoutTarget != null && SlideStateAction.IsGeometry(Description)
                                                 && SlideStateAction.IsGeometry(n.Description);
            var sameKind = n.Description == Description
                           && (_layoutTarget == null || SlideStateAction.IsMergeable(Description));
            if (!geometry && !sameKind) return false;

            _after = n._after;
            if (geometry && (Description == "Resize Element" || n.Description == "Resize Element"))
                Description = "Resize Element";
            return true;
        }
    }

    /// <summary>
    /// A theme added to or removed from the library. The library has more than one history (the designer window's
    /// and the playlist's), so the theme may not be where this step left it: one removed elsewhere stays removed, and
    /// one already there is not added again.
    /// </summary>
    internal sealed class ThemeStructureAction : IUndoableAction
    {
        private readonly ObservableCollection<BaseSlideTheme> _themes;
        private ThemeSnapshot _snapshot;
        private readonly int _index;
        private readonly bool _add;
        private bool _removedElsewhere;

        public ThemeStructureAction(ObservableCollection<BaseSlideTheme> themes, ThemeSnapshot snapshot, int index,
            bool add, string description)
        {
            _themes = themes;
            _snapshot = snapshot;
            _index = index;
            _add = add;
            Description = description;
        }

        public string Description { get; }

        public void Do()
        {
            if (_add) Insert();
            else Remove();
        }

        public void Undo()
        {
            if (_add) Remove();
            else Insert();
        }

        private void Insert()
        {
            if (_removedElsewhere || _themes.Any(t => t.Id == _snapshot.Template.Id)) return;

            // a fresh theme object with the saved settings and the same Id
            var theme = new BaseSlideTheme();
            theme.CopyFrom(_snapshot.Template);
            _themes.Insert(Math.Clamp(_index, 0, _themes.Count), theme);
        }

        private void Remove()
        {
            var theme = _themes.FirstOrDefault(t => t.Id == _snapshot.Template.Id);
            _removedElsewhere = theme == null;
            if (theme == null) return;

            // it may have been edited since, outside this history: that is what comes back
            _snapshot = ThemeSnapshot.Of(theme);
            _themes.Remove(theme);
        }
    }

    /// <summary>A theme's saved settings, with value equality.</summary>
    internal sealed class ThemeSnapshot : IEquatable<ThemeSnapshot>
    {
        private readonly string _key;

        private ThemeSnapshot(BaseSlideTheme template, string? layoutsXml, string key)
        {
            LayoutsXml = layoutsXml;
            Template = template;
            _key = key;
        }

        /// <summary>A private copy of the theme (never shown anywhere), used both to compare and to restore from.</summary>
        public BaseSlideTheme Template { get; }

        /// <summary>The layouts as saved; serialized once, as it is not cheap.</summary>
        public string? LayoutsXml { get; }

        public static ThemeSnapshot Of(BaseSlideTheme theme)
        {
            var copy = new BaseSlideTheme();
            copy.CopyFrom(theme);

            var layouts = copy.LayoutsXml;
            var key = new System.Text.StringBuilder(KeyOf(copy));
            Append(key, nameof(BaseSlideTheme.LayoutsXml), layouts);
            return new ThemeSnapshot(copy, layouts, key.ToString());
        }

        // The real settings only: the writable properties and public fields CopyFrom copies, minus the derived
        // "Calculated*" views. Those views update asynchronously, so including them (as serializing the theme to
        // XML would) makes the same settings compare as different depending on timing.
        private static readonly System.Reflection.PropertyInfo[] KeyProperties = typeof(BaseSlideTheme)
            .GetProperties()
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0
                        && !p.Name.StartsWith("Calculated", StringComparison.Ordinal)
                        // layouts are compared as one string, LayoutsXml, appended by Of
                        && p.PropertyType != typeof(CustomSlide)
                        && p.Name != nameof(BaseSlideTheme.LayoutsXml))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToArray();

        private static readonly System.Reflection.FieldInfo[] KeyFields = typeof(BaseSlideTheme)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .ToArray();

        private static string KeyOf(BaseSlideTheme theme)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var p in KeyProperties) Append(sb, p.Name, p.GetValue(theme));
            foreach (var f in KeyFields) Append(sb, f.Name, f.GetValue(theme));
            return sb.ToString();
        }

        private static void Append(System.Text.StringBuilder sb, string name, object? value)
        {
            // wrapper types whose ToString() says nothing about the value
            var text = value switch
            {
                null => "~",
                HandsLiftedApp.Data.Data.Models.Types.XmlFontFamily family => (string)family,
                HandsLiftedApp.Data.Data.Models.Types.XmlFontWeight weight => ((int)weight).ToString(),
                HandsLiftedApp.Data.Data.Models.Types.XmlColor colour => colour.ToString(),
                IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                _ => value.ToString() ?? "~",
            };
            sb.Append(name).Append('=').Append(text.Length).Append(':').Append(text).Append('\u0001');
        }

        public bool Equals(ThemeSnapshot? other) => other != null && _key == other._key;
        public override bool Equals(object? obj) => Equals(obj as ThemeSnapshot);
        public override int GetHashCode() => _key.GetHashCode();
    }

    /// <summary>Which of the three app-wide default themes a "Set as default" changes.</summary>
    public enum DefaultThemeKind
    {
        Song,
        SongMotionBackground,
        Scripture,
    }
}
