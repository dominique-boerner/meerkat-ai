using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Meerkat.Plugins.AI.Tests;

/// <summary>Runs a test on the UI thread of an application of its own, in a window no display shows.</summary>
internal static class Headless
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(Headless)));

    // Found by HeadlessUnitTestSession through reflection. Skia lays text out as on a screen, so lines wrap.
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>Fails the test if Avalonia complained meanwhile, above all about a binding that does not resolve.</summary>
    public static Task Run(Action test) => Session.Value.Dispatch(
        () =>
        {
            var log = new Complaints();
            var previous = Logger.Sink;
            Logger.Sink = log;
            try
            {
                test();
            }
            finally
            {
                Logger.Sink = previous;
            }

            Assert.Empty(log.Messages);
        },
        CancellationToken.None);

    /// <summary>As <see cref="Run(Action)"/>, for a test that waits for the widget it shows.</summary>
    public static Task Run(Func<Task> test) => Session.Value.Dispatch(
        async () =>
        {
            var log = new Complaints();
            var previous = Logger.Sink;
            Logger.Sink = log;
            try
            {
                await test();
            }
            finally
            {
                Logger.Sink = previous;
            }

            Assert.Empty(log.Messages);
            return true;
        },
        CancellationToken.None);

    public static Window Show(Control content, double width = 560, double height = 520)
    {
        var window = new Window { Content = content, Width = width, Height = height };
        window.Show();
        Settle();
        return window;
    }

    /// <summary>Lets layout, bindings and everything that was posted happen.</summary>
    public static void Settle()
    {
        for (var pass = 0; pass < 3; pass++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        Dispatcher.UIThread.RunJobs();
    }

    public static IEnumerable<T> All<T>(this Visual root)
        where T : Visual => root.GetVisualDescendants().OfType<T>();

    /// <summary>The only element of the type that carries the style class.</summary>
    public static T Classed<T>(this Visual root, string name)
        where T : Control => root.All<T>().Single(element => element.Classes.Contains(name));

    public static Button ButtonWith(this Visual root, string content) =>
        root.All<Button>().Single(button => button.IsEffectivelyVisible && button.Content as string == content);

    public static IEnumerable<T> Visible<T>(this Visual root)
        where T : Visual => root.All<T>().Where(visual => visual.IsEffectivelyVisible);

    /// <summary>Clicks the middle of a control, as a user would.</summary>
    public static void Click(this Window window, Control control)
    {
        Settle();
        var middle = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("The control is not in the window.");
        window.MouseMove(middle, RawInputModifiers.None);
        window.MouseDown(middle, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(middle, MouseButton.Left, RawInputModifiers.None);
        Settle();
    }

    public static void Press(this Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);

        // The key may just have closed the window.
        if (window.IsVisible)
        {
            window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        }

        Settle();
    }

    public static void Type(this Window window, string text)
    {
        window.KeyTextInput(text);
        Settle();
    }

    public static object? Focused(this Window window) => window.FocusManager?.GetFocusedElement();

    public static void ClickAt(this Window window, Point point)
    {
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Settle();
    }

    /// <summary>Lets bindings and layout catch up; scrolling to the end takes more than one pass.</summary>
    public static void Settle(Window window)
    {
        for (var pass = 0; pass < 5; pass++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    public static Point Middle(this Window window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
        ?? throw new InvalidOperationException("The control is not in the window.");

    /// <summary>The button the user sees with this tooltip.</summary>
    public static Button WithTip(Visual root, string tip) =>
        root.Visible<Button>().First(button => ToolTip.GetTip(button) as string == tip);

    private sealed class Complaints : ILogSink
    {
        public List<string> Messages { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) => Log(level, area, source, messageTemplate, []);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
        {
            if (IsEnabled(level, area))
            {
                Messages.Add($"{area}: {messageTemplate} [{string.Join(", ", propertyValues)}]");
            }
        }
    }
}
