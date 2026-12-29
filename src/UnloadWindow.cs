using Meitou.Data.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace Unload;

// Two buttons, what they would do, and what has nowhere to go
sealed class UnloadWindow(ModContext context)
{
    const string Id = "unload";
    const float Width = 440, Height = 262;

    bool _noWindow, _broken;
    long _asked;
    int _most;      // how much there was to do when it started, for the progress bar

    public void Register()
    {
        foreach (string name in new[] { Id, "mod:" + context.Id + ":" + Id })
            context.MeitouUi.AddPanel(name, new MeitouPanelOptions("Unload", Width, Height), (_, canvas, rect) => DrawSafely(canvas, rect));
        ModMenu.Add(context, "unload", 15, quick: false, (canvas, rect, _) =>
        {
            bool pressed = canvas.Button("unload-pill", rect, "Unload", selected: context.Interface.IsWindowOpen(Id), tooltip: "Empty everyone's bags into your chests, or tidy the chests up");
            if (pressed) Toggle();
            return pressed;
        });
    }

    public void Toggle()
    {
        if (context.Interface.IsWindowOpen(Id)) context.Interface.CloseWindow(Id);
        else if (!context.Interface.OpenWindow(Id)) _noWindow = true;
    }

    public void Frame(ModFrame frame)
    {
        if (_noWindow)
        {
            _noWindow = false;
            frame.Notify(context.MeitouUi.Active ? "Unload can't open its window. Meitou's log.txt says why." : "Unload only works with the Meitou interface, not the classic one.", error: true);
        }
        UnloadSystem.Wanted = context.Interface.IsWindowOpen(Id);
        if (!UnloadSystem.Wanted) _broken = false;
        // The simulation's own turns don't come while paused
        if (UnloadSystem.Wanted && frame.Paused && Environment.TickCount64 - _asked > 500)
        {
            _asked = Environment.TickCount64;
            Send(new GoCommand(Go.Refresh) { Tick = context.Tick });
        }
    }

    void Send(SimCommand command) => context.Enqueue(command);

    // The game keeps a window shut for good once drawing it fails, so a failure stays in here
    void DrawSafely(IMeitouCanvas c, UiRect r)
    {
        if (!_broken)
        {
            try
            {
                Draw(c, r);
                return;
            }
            catch (Exception e)
            {
                _broken = true;
                context.LogError("The window failed: " + e);
            }
        }
        float s = c.Scale;
        c.Text("Something went wrong. Close this and open it again.", r.X + 10 * s, r.Y + 30 * s, 12, c.Tokens.BadBright);
        c.Text("If it keeps happening, send me Meitou's log.txt.", r.X + 10 * s, r.Y + 50 * s, 12, c.Tokens.GreyedBright);
    }

    void Draw(IMeitouCanvas c, UiRect r)
    {
        var view = UnloadSystem.Published;
        float s = c.Scale, pad = 14 * s, x = r.X + pad, y = r.Y + pad * 0.7f, w = r.Width - 2 * pad, bw = 146 * s, bh = 32 * s;
        var t = c.Tokens;
        _most = view.Doing != Go.Stop ? Math.Max(_most, Math.Max(view.Left, 1)) : 0;
        if (view.Doing != Go.Stop)
        {
            c.Text(view.Doing == Go.Unload ? "Emptying the bags" : "Tidying up", x, y, 14, t.PaperLight);
            c.Text($"{view.Left} of {_most} left", x, y + 19 * s, 12, t.GreyedBright);
            if (c.Button("stop", new UiRect(x + w - bw, y + 1 * s, bw, bh), "Stop", danger: true, tooltip: "Everyone keeps what they carry right now")) Send(new GoCommand(Go.Stop) { Tick = context.Tick });
            c.ProgressBar("progress", new UiRect(x, y + 54 * s, w, 10 * s), 1 - (float)view.Left / _most);
            y += 92 * s;
        }
        else
        {
            // What each button would do is written next to it, and the one people come for is the light one
            var bags = new UiRect(x + w - bw, y + 1 * s, bw, bh);
            c.Text("Bags", x, y, 14, t.PaperLight);
            c.Text(view.Things == 0 ? "Nothing to put away" : $"{Count(view.Things, "thing", "things")} on {Count(view.People, "person", "people")}", x, y + 19 * s, 12, view.Things == 0 ? t.GreyedBright : t.Main);
            if (c.PaperButton("unload", bags, "Empty the bags", disabled: view.Things == 0,
                tooltip: "Everyone at home walks to the right chests and puts away what they carry. They keep what they wear, some food and first aid")) Send(new GoCommand(Go.Unload) { Tick = context.Tick });
            y += 46 * s;
            c.Text("Chests", x, y, 14, t.PaperLight);
            c.Text(view.Misplaced == 0 ? "Everything is in the right chest" : $"{Count(view.Misplaced, "thing is", "things are")} in the wrong chest", x, y + 19 * s, 12, view.Misplaced == 0 ? t.GreyedBright : t.Main);
            if (c.Button("tidy", new UiRect(bags.X, y + 1 * s, bw, bh), "Tidy up", disabled: view.Misplaced == 0,
                tooltip: "Up to four people carry things between your chests, so the same items end up together")) Send(new GoCommand(Go.Tidy) { Tick = context.Tick });
            y += 46 * s;
        }
        c.Rule(x, y, w, soft: true);
        y += 13 * s;

        if (view.Homeless.Count > 0)
        {
            Look.Heading(c, "No chest takes these", x, y);
            y += 18 * s;
            y = Wrapped(c, string.Join(", ", view.Homeless), x, y, w, 3) + 10 * s;
        }

        Look.Heading(c, "Chests left alone", x, y);
        y += 18 * s;
        if (view.Locked.Count == 0) Wrapped(c, "None. To keep a chest as it is, click it and press \"Unload: leave this alone\".", x, y, w, 2);
        else
        {
            Wrapped(c, string.Join(", ", view.Locked.GroupBy(l => l.Name).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} x{g.Count()}")), x, y, w, 2);
            if (c.Button("unlock", new UiRect(x + w - bw, y - 24 * s, bw, 22 * s), "Use them all again")) Send(new LockCommand("", false) { Tick = context.Tick });
        }
    }

    static string Count(int n, string one, string many) => n == 1 ? "1 " + one : $"{n} {many}";

    // Text over several lines. Gives back where the next thing goes
    static float Wrapped(IMeitouCanvas c, string text, float x, float y, float w, int lines)
    {
        float s = c.Scale;
        var words = new Queue<string>(text.Split(' '));
        for (int i = 0; i < lines && words.Count > 0; i++)
        {
            string line = words.Dequeue();
            if (i == lines - 1) line = Look.Fit(c, string.Join(" ", words.Prepend(line)), w, 12);
            else while (words.Count > 0 && Look.Measure(c, line + " " + words.Peek(), 12) <= w) line += " " + words.Dequeue();
            c.Text(line, x, y, 12, c.Tokens.Main);
            y += 17 * s;
        }
        return y;
    }
}
