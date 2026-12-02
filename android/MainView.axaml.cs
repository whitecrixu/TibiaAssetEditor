using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Assets_Editor;

/// <summary>Single-view shell: an app bar and a stack of pages (Android has no extra windows).</summary>
public partial class MainView : UserControl
{
    public static MainView Current { get; private set; } = null!;

    private sealed record Page(Control View, string Title, string? Subtitle, Control? Action);
    private readonly Stack<Page> _pages = new();
    private readonly HomePage _home;

    /// <summary>Leaves the app (set by the Android activity; the desktop preview closes its window).</summary>
    public static Action? Exit { get; set; }

    public MainView()
    {
        InitializeComponent();
        Current = this;
        _home = new HomePage();
        Push(_home, "Tibia MultiTool", $"v{UpdateCheck.CurrentVersionText} · Tibia 7.10 – 10.99 and 11+ clients, items.otb, items.xml");
        Workspace.ChangesChanged += () => OnUi(UpdateSaveButton);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        var top = TopLevel.GetTopLevel(this);
        if (top == null)
            return;

        // the system back gesture walks the page stack; on the home screen it asks before unsaved changes are lost
        top.BackRequested += async (_, args) =>
        {
            if (_pages.Count > 1)
            {
                args.Handled = true;
                Pop();
                return;
            }
            if (!Workspace.HasChanges)
                return;
            args.Handled = true;
            if (await ResolveChanges("Leave the app?"))
                Exit?.Invoke();
        };

        // Android 15 draws apps edge to edge: keep the content out of the status and navigation bars
        if (top.InsetsManager is { } insets)
        {
            Padding = insets.SafeAreaPadding;
            insets.SafeAreaChanged += (_, args) => Padding = args.SafeAreaPadding;
        }
    }

    public void Push(Control view, string title, string? subtitle = null, Control? action = null)
    {
        (_pages.Count > 0 ? _pages.Peek().View as IPage : null)?.OnHide();
        _pages.Push(new Page(view, title, subtitle, action));
        Show();
    }

    public void Pop()
    {
        if (_pages.Count <= 1)
            return;
        Page leaving = _pages.Pop();
        (leaving.View as IPage)?.OnLeave();
        Show();
        (_pages.Peek().View as IPage)?.OnReturn();
    }

    /// <summary>Back to the home screen (after the loaded data was replaced, open pages show stale objects).</summary>
    public void PopToHome()
    {
        while (_pages.Count > 1)
            (_pages.Pop().View as IPage)?.OnLeave();
        Show();
        _home.OnReturn();
    }

    public void SetHeader(string title, string? subtitle)
    {
        TitleText.Text = title;
        SubtitleText.Text = subtitle;
        SubtitleText.IsVisible = !string.IsNullOrEmpty(subtitle);
    }

    private void Show()
    {
        Page page = _pages.Peek();
        PageHost.Content = page.View;
        ActionHost.Content = page.Action;
        SetHeader(page.Title, page.Subtitle);
        BackButton.IsVisible = _pages.Count > 1;
        UpdateSaveButton();
    }

    private void Back_Click(object? sender, RoutedEventArgs e) => Pop();

    // ---- unsaved changes ----

    private void UpdateSaveButton()
    {
        SaveButton.IsVisible = Workspace.HasChanges;
        ToolTip.SetTip(SaveButton, Workspace.HasChanges ? "Save " + Workspace.ChangedFiles : null);
    }

    private async void Save_Click(object? sender, RoutedEventArgs e) => await _home.SaveAll();

    /// <summary>
    /// Before something that would lose unsaved edits: asks to save, discard or cancel. True when it may go on
    /// (nothing changed, saved, or discarded).
    /// </summary>
    public async Task<bool> ResolveChanges(string action)
    {
        if (!Workspace.HasChanges)
            return true;
        int choice = await Ask(action, $"{Workspace.ChangedFiles} has unsaved changes.", "Save", "Discard changes", "Cancel");
        if (choice == 0)
            return await _home.SaveAll() && !Workspace.HasChanges;
        if (choice == 1)
        {
            Exception? error = await RunBusy("Discarding changes…", () => Task.Run(Workspace.Discard));
            PopToHome();
            if (error != null)
            {
                Notify("Discarding failed: " + error.Message);
                return false;
            }
            Notify("Changes discarded.");
            return true;
        }
        return false;
    }

    // ---- questions ----

    private TaskCompletionSource<int>? _ask;

    /// <summary>Shows a question with buttons (the first one is the main action); returns the index picked, -1 when dismissed.</summary>
    public Task<int> Ask(string title, string text, params string[] buttons)
    {
        _ask?.TrySetResult(-1);
        var tcs = _ask = new TaskCompletionSource<int>();
        AskTitle.Text = title;
        AskText.Text = text;
        AskButtons.Children.Clear();
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var button = new Button { Content = buttons[i], HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            if (i == 0)
            {
                button.Classes.Add("Primary");
                if (this.TryFindResource("SolidButton", out object? theme) && theme is Avalonia.Styling.ControlTheme solid)
                    button.Theme = solid;
            }
            button.Click += (_, _) =>
            {
                AskOverlay.IsVisible = false;
                tcs.TrySetResult(index);
            };
            AskButtons.Children.Add(button);
        }
        AskOverlay.IsVisible = true;
        return tcs.Task;
    }

    // ---- messages ----

    private CancellationTokenSource? _toastTimer;

    /// <summary>A short message at the bottom of the screen; it also goes to the log on the home screen.</summary>
    public static void Notify(string text)
    {
        AppLog.Add(text);
        OnUi(() => Current?.ShowToast(text));
    }

    private async void ShowToast(string text)
    {
        _toastTimer?.Cancel();
        var cts = _toastTimer = new CancellationTokenSource();
        ToastText.Text = text;
        Toast.IsVisible = true;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(text.Length / 15.0, 3, 8)), cts.Token);
            Toast.IsVisible = false;
        }
        catch (TaskCanceledException)
        {
        }
    }

    private void Toast_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _toastTimer?.Cancel();
        Toast.IsVisible = false;
    }

    // ---- busy overlay ----

    public void ShowBusy(string text)
    {
        BusyText.Text = text;
        BusyDetail.Text = "";
        BusyProgress.IsIndeterminate = true;
        BusyOverlay.IsVisible = true;
    }

    public void ReportBusy(int percent, string detail)
    {
        BusyProgress.IsIndeterminate = false;
        BusyProgress.Value = percent;
        BusyDetail.Text = detail;
    }

    public void HideBusy() => BusyOverlay.IsVisible = false;

    /// <summary>Runs work off the UI thread behind the busy overlay; errors go to the log and are returned.</summary>
    public async Task<Exception?> RunBusy(string text, Func<Task> work)
    {
        ShowBusy(text);
        try
        {
            await Task.Run(work);
            return null;
        }
        catch (Exception ex)
        {
            AppLog.Add("Error: " + ex.Message);
            return ex;
        }
        finally
        {
            HideBusy();
        }
    }

    public static void OnUi(Action action) => Dispatcher.UIThread.Post(action);
}

/// <summary>Pages that refresh when they are shown again or clean up when they are hidden or closed.</summary>
public interface IPage
{
    void OnReturn() { }
    void OnHide() { }
    void OnLeave() { }
}
