using System.Numerics;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Data.Ui;
using Meitou.Modding;

// How these mods' windows look, so the same thing looks the same in all of them. The same file is in each mod:
// a yellow stroke means picked, a switch keeps its name and shows on or off with its dot, a list line has a box to tick and can be clicked anywhere,
// and the light button at the bottom right is the one that does the job. All sizes are for a normal screen and get multiplied by the canvas scale
static class Look
{
    static readonly Vector4 Lit = new(0.13f, 0.105f, 0.075f, 1);

    // Older Meitou versions can't draw plain boxes or measure text for mods, so both are looked up here. Without the boxes the game's own pressed
    // button shows what's picked, and without the measuring a width is an estimate
    static readonly Action<IMeitouCanvas, UiRect, Vector4, float>? Paint = Find<Action<IMeitouCanvas, UiRect, Vector4, float>>("Fill");
    static readonly Func<IMeitouCanvas, string, float, float>? Ruler = Find<Func<IMeitouCanvas, string, float, float>>("MeasureText");

    static readonly Dictionary<(string Text, float Size), float> Widths = [];
    static readonly Dictionary<(string Text, float Size, int Room), string> Fitted = [];
    static float _scale;

    // The canvas method with this name, called with the first few of its values and its own defaults for the rest
    static T? Find<T>(string name) where T : Delegate
    {
        try
        {
            var wants = typeof(T).GetMethod("Invoke")!.GetParameters();
            var method = typeof(IMeitouCanvas).GetMethod(name)!;
            var has = method.GetParameters();
            var given = wants.Select(p => Expression.Parameter(p.ParameterType)).ToArray();
            var values = has.Select((p, i) => i + 1 < given.Length ? given[i + 1]
                : p.DefaultValue is { } value ? Expression.Constant(value, p.ParameterType) : (Expression)Expression.Default(p.ParameterType));
            return Expression.Lambda<T>(Expression.Call(given[0], method, values), given).Compile();
        }
        catch (Exception) { return null; }
    }

    static void Fill(IMeitouCanvas c, UiRect at, Vector4 colour, float radius) => Paint?.Invoke(c, at, colour, radius);

    // How wide a text is. Remembered, since the same texts come back every frame
    public static float Measure(IMeitouCanvas c, string text, float size)
    {
        if (_scale != c.Scale || Widths.Count > 4000)
        {
            _scale = c.Scale;
            Widths.Clear();
            Fitted.Clear();
        }
        if (Widths.TryGetValue((text, size), out float width)) return width;
        return Widths[(text, size)] = Ruler?.Invoke(c, text, size) ?? text.Length * size * 0.52f * c.Scale;
    }

    // The text, or as much of it as there's room for
    public static string Fit(IMeitouCanvas c, string text, float room, float size)
    {
        if (Measure(c, text, size) <= room) return text;
        var key = (text, size, (int)room);
        if (Fitted.TryGetValue(key, out var there)) return there;
        int low = 0, high = text.Length;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            float wide = Ruler?.Invoke(c, text[..middle] + "...", size) ?? (middle + 3) * size * 0.52f * c.Scale;
            if (wide <= room) low = middle;
            else high = middle - 1;
        }
        if (Fitted.Count > 4000) Fitted.Clear();
        return Fitted[key] = text[..low].TrimEnd(' ', ',') + "...";
    }

    static void Stroke(IMeitouCanvas c, UiRect r)
    {
        float edge = 1.5f * c.Scale;
        Fill(c, new UiRect(r.X - edge, r.Y - edge, r.Width + 2 * edge, r.Height + 2 * edge), c.Tokens.BrassLight, 5);
    }

    // One of a few choices, of which one is picked
    public static bool Option(IMeitouCanvas c, string id, UiRect r, string label, bool picked, string? tooltip = null)
    {
        if (picked) Stroke(c, r);
        return c.Button(id, r, label, selected: picked, tooltip: tooltip);
    }

    // Choices next to each other that belong together. Gives the one that was pressed, or -1
    public static int Options(IMeitouCanvas c, string id, UiRect r, IReadOnlyList<(string Label, string? Tooltip)> all, int picked)
    {
        float gap = 5 * c.Scale, w = (r.Width - (all.Count - 1) * gap) / all.Count;
        int pressed = -1;
        for (int i = 0; i < all.Count; i++)
            if (Option(c, id + i, new UiRect(r.X + i * (w + gap), r.Y, w, r.Height), all[i].Label, i == picked, all[i].Tooltip) && i != picked) pressed = i;
        return pressed;
    }

    // A list line you pick. The text goes on top of it
    public static bool Row(IMeitouCanvas c, string id, UiRect r, bool picked, string? tooltip = null)
    {
        if (picked) Stroke(c, r);
        bool pressed = c.Button(id, r, "", selected: picked, tooltip: tooltip);
        if (picked) Fill(c, r, Lit, 4);
        return pressed;
    }

    // A list line with a box to tick at its right end, and a word next to the box while it's ticked. A click anywhere on the line counts
    public static bool TickRow(IMeitouCanvas c, string id, UiRect r, string label, bool on, bool disabled = false, string? tooltip = null)
    {
        bool pressed = c.Button(id, r, "", disabled: disabled, tooltip: tooltip);
        if (on) Fill(c, r, Lit, 4);
        return pressed | Box(c, id, r, label, on, tooltip) && !disabled;
    }

    public static bool Box(IMeitouCanvas c, string id, UiRect r, string label, bool on, string? tooltip)
    {
        float s = c.Scale, side = 16 * s, x = r.X + r.Width - side - 8 * s;
        if (on) Right(c, label, x - 8 * s, r.Y + (r.Height - 13 * s) / 2, 12, c.Tokens.BrassLight);
        return c.Tick(id + "-box", new UiRect(x, r.Y + (r.Height - side) / 2, side, side), on, tooltip);
    }

    // The first time a window opens, .NET still has to get its code ready, and that's a short stop in the game. This does it in the background
    // while the game loads. It only prepares the code and does nothing in the game
    public static void Warm() => Task.Run(() =>
    {
        const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        try
        {
            RuntimeHelpers.RunClassConstructor(typeof(Look).TypeHandle);        // looks up the canvas methods above
            foreach (var type in typeof(Look).Assembly.GetTypes())
            {
                if (type.ContainsGenericParameters) continue;
                foreach (var method in type.GetMethods(Own).Cast<MethodBase>().Concat(type.GetConstructors(Own)))
                    try
                    {
                        if (!method.IsAbstract && !method.ContainsGenericParameters) RuntimeHelpers.PrepareMethod(method.MethodHandle);
                    }
                    catch (Exception) { }       // something this Meitou version doesn't have. The code that uses it handles that itself
            }
        }
        catch (Exception) { }
    });

    public static void Heading(IMeitouCanvas c, string text, float x, float y) => c.Text(text, x, y, 11, c.Tokens.BrassLight, true);

    // Text that ends at x, so numbers under each other line up
    public static float Right(IMeitouCanvas c, string text, float x, float y, float size, Vector4 colour)
    {
        float w = Measure(c, text, size);
        c.Text(text, x - w, y, size, colour);
        return w;
    }

    // A list in a box. The game's buttons ignore the box's edge, so it moves a whole line at a time and the lines always fill it
    public static void List(IMeitouCanvas c, string id, UiRect r, int count, float rowH, Action<int, UiRect> draw)
    {
        float s = c.Scale, gap = 5 * s, side = 6 * s;
        int fits = Math.Max(1, (int)((r.Height - gap) / (rowH + gap)));
        bool scrolls = count > fits;
        float pitch = scrolls ? (r.Height - gap) / fits : rowH + gap, content = scrolls ? count * pitch + gap : r.Height;
        float offset = c.BeginScrollWell(id, r, content);
        try
        {
            int first = scrolls ? Math.Clamp((int)MathF.Round(offset / pitch), 0, count - fits) : 0;
            for (int i = first; i < Math.Min(count, first + fits); i++)
                draw(i, new UiRect(r.X + side, r.Y + gap + (i - first) * pitch, r.Width - 2 * side - (scrolls ? 9 * s : 0), pitch - gap));
        }
        finally { c.EndScrollWell(); }
        ScrollBar(c, r, content, offset);
    }

    // The scroll well takes the wheel and a drag on its right edge but draws no bar, so this draws one where the game takes the drag
    public static void ScrollBar(IMeitouCanvas c, UiRect well, float content, float offset)
    {
        float most = content - well.Height;
        if (most <= 1) return;
        float s = c.Scale, track = MathF.Max(16, well.Height - 8), thumb = Math.Clamp(track * well.Height / content, MathF.Min(track, 20), track);
        float x = well.X + well.Width - 9 * s;
        c.Well(new UiRect(x, well.Y + 4, 6 * s, track), 3 * s);
        c.PaperCard(new UiRect(x, well.Y + 4 + offset / most * (track - thumb), 6 * s, thumb), 3 * s);
    }
}
