using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

public partial class DownloadWindow : Window
{
    readonly Repo repo;
    string? url;
    bool busy;
    public string DownloadedPath { get; private set; } = "";

    public DownloadWindow(string addons)
    {
        repo = new Repo(addons, _ => { });
        InitializeComponent();
        PathLabel.Text = addons;
        Loaded += (_, _) => Link.Focus();
        Closing += (_, args) => args.Cancel = busy;
    }

    void LinkChanged(object sender, TextChangedEventArgs args)
    {
        url = null;
        Choices.ItemsSource = null;
        PathLabel.Text = repo.Dir;
        SetBusy(false);
    }

    void SetBusy(bool value)
    {
        busy = value;
        Link.IsEnabled = LoadButton.IsEnabled = CancelButton.IsEnabled = !value;
        Choices.IsEnabled = DownloadButton.IsEnabled = !value && url != null;
        LoadButton.IsDefault = url == null;
        DownloadButton.IsDefault = url != null;
        Progress.Visibility = value ? Visibility.Visible : Visibility.Hidden;
    }

    async void FindBranches(object sender, RoutedEventArgs args)
    {
        url = null;
        Choices.ItemsSource = null;
        SetBusy(true);
        try
        {
            var remote = Repo.GitHubUrl(Link.Text);
            PathLabel.Text = Repo.DestinationFor(repo.Dir, remote);
            Status.Text = "Looking for branches…";
            Choices.ItemsSource = await Task.Run(() => repo.RemoteBranches(remote));
            Choices.SelectedIndex = 0;
            url = remote;
            Status.Text = "Choose a branch to download. You can switch branches later.";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { SetBusy(false); }
    }

    async void Download(object sender, RoutedEventArgs args)
    {
        if (url is not string remote || Choices.SelectedItem is not string branch) return;
        SetBusy(true);
        Status.Text = $"Downloading {branch}…";
        try { DownloadedPath = await Task.Run(() => repo.CloneAddon(remote, branch)); }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { SetBusy(false); }
        if (DownloadedPath != "") DialogResult = true;
    }
}
