using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Assets_Editor;

public partial class HomePage : UserControl, IPage
{
    private IStorageFolder? _clientFolder;
    private IStorageFolder? _serverFolder;
    private UpdateCheck.Release? _update;
    private bool _started;

    public HomePage()
    {
        InitializeComponent();
        LogList.ItemsSource = AppLog.Lines;
        VersionText.Text = "v" + UpdateCheck.CurrentVersionText;
        Refresh();
    }

    protected override async void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_started)
            return;
        _started = true;

        _clientFolder = await OpenBookmark(Workspace.Settings.ClientBookmark);
        _serverFolder = await OpenBookmark(Workspace.Settings.ServerBookmark);

        // files from the last session (or copied into the workspace over USB / adb); modern clients read their
        // sprite sheets from the picked folder
        await Workspace.SetSheetFolder(_clientFolder);
        if (Workspace.HasClientFiles)
            await LoadClient();
        if (Workspace.HasServerFiles)
            await LoadServer();
        Refresh();

        await CheckUpdates(manual: false);
    }

    public void OnReturn() => Refresh();

    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private async Task<IStorageFolder?> OpenBookmark(string? bookmark)
    {
        if (string.IsNullOrEmpty(bookmark) || Storage == null)
            return null;
        try
        {
            return await Storage.OpenFolderBookmarkAsync(bookmark);
        }
        catch (Exception ex)
        {
            AppLog.Add("The folder chosen last time is no longer available: " + ex.Message);
            return null;
        }
    }

    private void Refresh()
    {
        if (Workspace.ClientLoaded)
        {
            var t = Workspace.Things!;
            ClientStatus.Text = $"{t.Object.Count:N0} items · {t.Outfit.Count:N0} outfits · {t.Effect.Count:N0} effects · {t.Missile.Count:N0} missiles · {Workspace.SpriteCount:N0} sprites" +
                                $"\n{Workspace.ClientDescription}";
        }
        else
            ClientStatus.Text = "Not loaded. Choose the client folder: Tibia.dat / Tibia.spr (7.10 – 10.99, e.g. data/things/860) or the assets folder with catalog-content.json (11 and newer).";

        ClientFolder.Text = "Folder: " + Workspace.Settings.ClientFolderName + (_clientFolder == null && Workspace.Settings.ClientFolderName != null ? " (no access, choose it again to save there)" : "");
        ClientFolder.IsVisible = Workspace.Settings.ClientFolderName != null;
        ReloadClientButton.IsEnabled = _clientFolder != null;
        BrowseButton.IsEnabled = Workspace.ClientLoaded;

        if (Workspace.ServerLoaded)
            ServerStatus.Text = $"{Workspace.OtbItems?.Count ?? 0:N0} items.otb entries · {ItemsXml.Items.Count:N0} items.xml entries";
        ServerFolder.Text = "Folder: " + Workspace.Settings.ServerFolderName + (_serverFolder == null && Workspace.Settings.ServerFolderName != null ? " (no access, choose it again to save there)" : "");
        ServerFolder.IsVisible = Workspace.Settings.ServerFolderName != null;
        ReloadServerButton.IsEnabled = _serverFolder != null;

        var changed = new List<string>();
        if (Workspace.DatDirty) changed.Add("Tibia.dat");
        if (Workspace.OtbDirty) changed.Add("items.otb");
        if (Workspace.XmlDirty) changed.Add("items.xml");
        ChangesStatus.Text = changed.Count == 0 ? "No changes." : "Changed: " + string.Join(", ", changed);
        SaveButton.IsEnabled = changed.Count > 0;
    }

    // ---- loading ----

    private async Task LoadClient()
    {
        var progress = new Progress<int>(p => MainView.Current.ReportBusy(p, "Reading sprite table"));
        Exception? error = await MainView.Current.RunBusy("Loading Tibia.dat / Tibia.spr…", () => Task.Run(() => Workspace.LoadClient(progress)));
        if (error != null)
            MainView.Notify("The client could not be loaded: " + error.Message);
    }

    private async Task LoadServer()
    {
        Exception? error = await MainView.Current.RunBusy("Loading items.otb / items.xml…", () => Task.Run(Workspace.LoadServer));
        if (error != null)
            MainView.Notify("The server files could not be loaded: " + error.Message);
    }

    private static Task<bool> ConfirmDiscard(string action) => MainView.Current.ResolveChanges(action);

    private async Task<IStorageFolder?> PickFolder(string title)
    {
        if (Storage == null)
            return null;
        var folders = await Storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.FirstOrDefault();
    }

    private async void ChooseClient_Click(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmDiscard("Choose another client folder?"))
            return;
        IStorageFolder? picked = await PickFolder("Client folder (Tibia.dat or catalog-content.json)");
        if (picked == null)
            return;

        MainView.Current.ShowBusy("Looking for the client files…");
        IStorageFolder? folder = await Workspace.FindFolderWith(picked, ModernAssets.CatalogFile)
                                 ?? await Workspace.FindFolderWith(picked, "Tibia.dat");
        MainView.Current.HideBusy();
        if (folder == null)
        {
            MainView.Notify($"No Tibia.dat or {ModernAssets.CatalogFile} in {picked.Name} or its subfolders.");
            return;
        }

        await ImportClient(folder);
        if (!Workspace.ClientLoaded)
            return;
        _clientFolder = folder;
        Workspace.Settings.ClientBookmark = await folder.SaveBookmarkAsync();
        Workspace.Settings.ClientFolderName = await DisplayName(folder);
        Workspace.SaveSettings();
        Refresh();
    }

    private async void ReloadClient_Click(object? sender, RoutedEventArgs e)
    {
        if (_clientFolder == null || !await ConfirmDiscard("Reload the client files?"))
            return;
        await ImportClient(_clientFolder);
        Refresh();
    }

    private async Task ImportClient(IStorageFolder folder)
    {
        var progress = new Progress<(string file, int percent)>(p => MainView.Current.ReportBusy(p.percent, "Copying " + p.file));
        string[] names = [];
        Exception? error = await MainView.Current.RunBusy("Copying the client files…", async () =>
        {
            names = await Workspace.ClientFilesIn(folder);
            await Workspace.CopyIn(folder, Workspace.ClientDir, names, progress);
            Workspace.RemoveOtherClientFiles(names);
        });
        if (error != null)
        {
            MainView.Notify("Copy failed: " + error.Message);
            return;
        }
        MainView.Current.ShowBusy("Reading the client folder…");
        await Workspace.SetSheetFolder(folder);
        MainView.Current.HideBusy();
        await LoadClient();
        MainView.Current.PopToHome();
        if (Workspace.ClientLoaded)
            MainView.Notify($"Client loaded: {Workspace.Things!.Object.Count:N0} items, {Workspace.Things.Outfit.Count:N0} outfits.");
    }

    private async void ChooseServer_Click(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmDiscard("Choose another server folder?"))
            return;
        IStorageFolder? picked = await PickFolder("Folder with items.otb and items.xml");
        if (picked == null)
            return;

        MainView.Current.ShowBusy("Looking for items.otb…");
        IStorageFolder? folder = await Workspace.FindFolderWith(picked, "items.otb")
                                 ?? await Workspace.FindFolderWith(picked, "items.xml");
        MainView.Current.HideBusy();
        if (folder == null)
        {
            MainView.Notify($"No items.otb or items.xml in {picked.Name} or its subfolders.");
            return;
        }

        await ImportServer(folder);
        _serverFolder = folder;
        Workspace.Settings.ServerBookmark = await folder.SaveBookmarkAsync();
        Workspace.Settings.ServerFolderName = await DisplayName(folder);
        Workspace.SaveSettings();
        Refresh();
    }

    private async void ReloadServer_Click(object? sender, RoutedEventArgs e)
    {
        if (_serverFolder == null || !await ConfirmDiscard("Reload the server files?"))
            return;
        await ImportServer(_serverFolder);
        Refresh();
    }

    private async Task ImportServer(IStorageFolder folder)
    {
        Exception? error = await MainView.Current.RunBusy("Copying the server files…",
            () => Workspace.CopyIn(folder, Workspace.ServerDir, Workspace.ServerFiles, null));
        if (error != null)
        {
            MainView.Notify("Copy failed: " + error.Message);
            return;
        }
        await LoadServer();
        MainView.Current.PopToHome();
        if (Workspace.ServerLoaded)
            MainView.Notify($"Server loaded: {Workspace.OtbItems?.Count ?? 0:N0} items.otb entries, {ItemsXml.Items.Count:N0} items.xml entries.");
    }

    private static async Task<string> DisplayName(IStorageFolder folder)
    {
        try
        {
            var parent = await folder.GetParentAsync();
            return parent != null ? $"{parent.Name}/{folder.Name}" : folder.Name;
        }
        catch
        {
            return folder.Name;
        }
    }

    private void Browse_Click(object? sender, RoutedEventArgs e)
    {
        MainView.Current.Push(new ThingsPage(), "Things", Workspace.Modern ? "Tibia 11+ assets" : Workspace.Version?.Name);
    }

    // ---- save ----

    private async void Save_Click(object? sender, RoutedEventArgs e) => await SaveAll();

    private bool _saving;

    /// <summary>
    /// Writes the changed files into the workspace, then into the chosen folders. True when everything reached
    /// the folders; the result is shown as a message either way.
    /// </summary>
    public async Task<bool> SaveAll()
    {
        if (_saving || !Workspace.HasChanges)
            return !Workspace.HasChanges;
        _saving = true;
        try
        {
            List<(string dir, string name)> written = new();
            Exception? error = await MainView.Current.RunBusy("Saving…", () => Task.Run(() => written = Workspace.SaveLocal()));
            if (error != null)
            {
                MainView.Notify("Save failed, nothing was copied to your folders: " + error.Message);
                return false;
            }

            var done = new List<string>();
            var problems = new List<string>();
            foreach (var group in written.GroupBy(w => w.dir))
            {
                bool client = group.Key == Workspace.ClientDir;
                IStorageFolder? target = client ? _clientFolder : _serverFolder;
                string names = string.Join(", ", group.Select(g => g.name));
                if (target == null)
                {
                    problems.Add($"{names} is saved in the app only: choose the {(client ? "client" : "server")} folder again to write it there.");
                    continue;
                }

                Exception? copyError = await MainView.Current.RunBusy($"Writing {names}…",
                    () => Workspace.CopyOut(target, group.Key, group.Select(g => g.name)));
                if (copyError == null)
                    done.Add($"{names} to {target.Name}");
                else
                    problems.Add($"{names} is saved in the app, but writing to {target.Name} failed: {copyError.Message}");
            }

            MainView.Notify(string.Join("\n", (done.Count > 0 ? new[] { "Saved " + string.Join("; ", done) + " (previous version kept as -bak)." } : [])
                .Concat(problems)));
            return problems.Count == 0;
        }
        finally
        {
            _saving = false;
            Refresh();
        }
    }

    // ---- updates ----

    private async Task CheckUpdates(bool manual)
    {
        UpdateCheck.Release? release = await UpdateCheck.FindNewer();
        if (release == null)
        {
            if (manual)
                MainView.Notify($"You have the newest version ({UpdateCheck.CurrentVersionText}).");
            return;
        }
        if (!manual && release.Tag == Workspace.Settings.SkippedUpdate)
            return;

        _update = release;
        UpdateTitle.Text = $"Update available: {release.Name}";
        UpdateNotes.Text = release.Notes;
        UpdateCard.IsVisible = true;
    }

    private async void CheckUpdates_Click(object? sender, RoutedEventArgs e) => await CheckUpdates(manual: true);

    private async void UpdateDownload_Click(object? sender, RoutedEventArgs e)
    {
        if (_update == null)
            return;
        var launcher = TopLevel.GetTopLevel(this)?.Launcher;
        if (launcher != null)
            await launcher.LaunchUriAsync(new Uri(_update.DownloadUrl));
    }

    private void UpdateSkip_Click(object? sender, RoutedEventArgs e)
    {
        if (_update == null)
            return;
        Workspace.Settings.SkippedUpdate = _update.Tag;
        Workspace.SaveSettings();
        UpdateCard.IsVisible = false;
    }
}
