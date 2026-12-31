using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;

public partial class SyncWindow : Window
{
    readonly string addons=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"My Games","ArmaReforgerWorkbench","addons");
    readonly string config=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"N8AddonSync","last.txt");
    string Saved=>Path.Combine(Path.GetDirectoryName(config)!,"repositories.txt");
    readonly Dictionary<string,string> drafts=new(StringComparer.OrdinalIgnoreCase);
    Repo? repo;
    State? state;
    bool busy;
    bool checking, offline;
    readonly System.Windows.Threading.DispatcherTimer branchTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    BranchPopup? notification;
    [STAThread] public static void Main(string[] args)
    {
        if (Updater.Start(args)) return;
        new Application().Run(new SyncWindow());
    }
    public SyncWindow() {
        InitializeComponent();
        VersionLabel.Text = "v" + Updater.Current;
        branchTimer.Tick += PollBranches;
        Closed += (_, _) => { branchTimer.Stop(); notification?.Close(); };
        Closing+=(s,e)=>{if(busy){e.Cancel=true;Log("Wait for Git to finish before closing.");}};
        Loaded+=(s,e)=>{
            string last=addons;
            try {if(File.Exists(config)) last=File.ReadAllText(config);}catch{}
            Populate(last);
            branchTimer.Start();
        };
    }
    void Log(string text) {
        if(!Dispatcher.CheckAccess()){Dispatcher.Invoke(()=>Log(text));return;}
        Activity.AppendText(DateTime.Now.ToString("HH:mm")+"   "+text+"\n");Activity.ScrollToEnd();
    }
    void Populate(string path) {
        var dirs=new List<string>();
        try {
            if(File.Exists(Saved)) dirs.AddRange(File.ReadAllLines(Saved).Where(Directory.Exists));
            var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach(var loc in new[]{addons,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"GitHub"),Path.Combine(home,"source","repos"),Path.Combine(home,"GitHub")})
            if(Directory.Exists(loc)) dirs.AddRange(Directory.GetDirectories(loc).Where(p=>!Path.GetFileName(p).StartsWith(".n8-download-") && Path.Exists(Path.Combine(p,".git")) && new Repo(p,Log).IsRoot()));}
        catch(Exception e){Log(e.Message);}
        if(Directory.Exists(path)&&Path.Exists(Path.Combine(path,".git")))dirs.Add(path);
        var items=dirs.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p=>p).Select(p=>new DirectoryInfo(p)).ToList();
        Folders.ItemsSource=items;
        if(items.Count==0){Log("Browse to a local Git repository to begin.");SetBusy(false);return;}
        Folders.SelectedItem=items.Find(p=>p.FullName.Equals(path,StringComparison.OrdinalIgnoreCase))??items[0];
    }
    void SetBusy(bool value){
        busy=value;
        UpdateButton.IsEnabled=!value;
        SettingsButton.IsEnabled=!value&&state!=null;
        CheckBranchesButton.IsEnabled=!value&&state!=null;
        Picker.IsEnabled=Notes.IsEnabled=!value;
        CreateButton.IsEnabled=Branch.IsEnabled=!value&&state!=null;
        StashButton.IsEnabled = !value && state != null && state.Files.Length > 0 && state.Stash == null;
        RestoreStashButton.IsEnabled = DeleteStashButton.IsEnabled = !value && state?.Stash != null;
        Progress.Visibility=value?Visibility.Visible:Visibility.Hidden;
        Progress.IsIndeterminate=value;
        PullButton.IsEnabled=PushButton.IsEnabled=MergeButton.IsEnabled=!value&&state!=null;
    }
    async void PollBranches(object? sender, EventArgs args)
    {
        if (checking || busy || repo == null || state == null || !state.NotifyBranches ||
            Branch.IsDropDownOpen || Folders.IsDropDownOpen || OwnedWindows.Count != 0) return;
        var selected = repo;
        var snapshot = state;
        checking = true;
        try
        {
            var result = await Task.Run(() =>
            {
                var changes = selected.PollBranches(snapshot);
                return (changes, branches: selected.Branches(snapshot, false));
            });
            if (repo != selected || state != snapshot || busy) return;
            offline = false;
            if (!Branch.IsDropDownOpen && Branch.ItemsSource is string[] names && !names.SequenceEqual(result.branches))
            {
                Branch.ItemsSource = result.branches;
                Branch.SelectedItem = snapshot.Branch;
            }
            Notify(selected, result.changes);
        }
        catch (Exception ex)
        {
            if (!offline && repo == selected) Log("Automatic branch check paused. Retrying in one minute. " + ex.Message);
            offline = true;
        }
        finally { checking = false; }
    }
    void Notify(Repo selected, BranchNotice[] changes)
    {
        if (changes.Length == 0) return;
        foreach (var change in changes)
            Log($"{(change.NewBranch ? "New branch" : "Push")} • {change.Name} • {change.Subject} ({change.Commit[..8]})");
        notification?.Close();
        notification = new BranchPopup(Path.GetFileName(selected.Dir), changes, () =>
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            if (repo == selected && !busy) CheckBranches(this, new RoutedEventArgs());
        });
        notification.Closed += (_, _) => notification = null;
        notification.Show();
    }
    async void CheckBranches(object sender, RoutedEventArgs args)
    {
        if (busy || repo == null || state == null) return;
        var selected = repo;
        var snapshot = state;
        SetBusy(true);
        try
        {
            Log("Checking all branches on " + snapshot.Alias + "…");
            var rows = await Task.Run(() => selected.CheckBranches(snapshot));
            await Read(selected);
            var dialog = new BranchReportWindow(snapshot, rows, Destination.Text) { Owner = this };
            Log(dialog.Summary);
            dialog.ShowDialog();
        }
        catch (Exception ex) { Log("Branch check failed. " + ex.Message); }
        finally { SetBusy(false); }
    }
    async void Settings(object sender, RoutedEventArgs args)
    {
        if (busy || repo == null || state == null) return;
        var selected = repo;
        var dialog = new SettingsWindow(Path.GetFileName(selected.Dir), state.IgnoreDatabase, state.NotifyBranches) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var ignore = dialog.IgnoreDatabase;
        var notify = dialog.NotifyBranches;
        var previous = state;
        SetBusy(true);
        try
        {
            await Task.Run(() =>
            {
                if (previous.IgnoreDatabase != ignore) selected.SetIgnoreDatabase(ignore);
                if (previous.NotifyBranches != notify) selected.SetBranchNotifications(notify);
            });
            await Read(selected);
            if (!notify) notification?.Close();
            Log("Settings saved for " + Path.GetFileName(selected.Dir) + ".");
        }
        catch (Exception ex) { Log("Settings error. " + ex.Message); }
        finally { SetBusy(false); }
    }
    void DownloadMod(object sender, RoutedEventArgs args)
    {
        var dialog = new DownloadWindow(addons) { Owner = this };
        if (dialog.ShowDialog() == true) Populate(dialog.DownloadedPath);
    }
    async void CheckUpdates(object sender, RoutedEventArgs args)
    {
        if (busy) return;
        SetBusy(true);
        try
        {
            Log("Checking for updates…");
            var result = await Updater.Check(version => Confirm(
                $"N8 Addon Sync v{version} is ready. Download and restart now?\n\nSave any draft descriptions first."));
            if (result == UpdateResult.Started) Application.Current.Shutdown();
            else if (result == UpdateResult.Current) Log($"N8 Addon Sync v{Updater.Current} is up to date.");
            else Log("Update postponed.");
        }
        catch (Exception ex) { Log("Update check failed. " + ex.Message); }
        finally { SetBusy(false); }
    }
    void Browse(object sender,RoutedEventArgs args) {
        using var dlg=new System.Windows.Forms.FolderBrowserDialog {InitialDirectory=addons,ShowNewFolderButton=false,Description="Choose a local Git repository"};
        if(dlg.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
        if(!Path.Exists(Path.Combine(dlg.SelectedPath,".git"))){Log("That folder isn't a Git repo. Choose the folder containing .git.");return;}
        Populate(dlg.SelectedPath);
    }
    void Refresh(object s,RoutedEventArgs e)=>Populate(repo?.Dir??"");
    async void SelectRepo(object s,SelectionChangedEventArgs e){
        if(Folders.SelectedItem is not DirectoryInfo folder||busy)return;
        if(repo!=null) drafts[repo.Dir]=Notes.Text;
        notification?.Close();
        repo=new Repo(folder.FullName,Log);
        offline = false;
        FolderPath.Text=folder.FullName;FolderPath.ToolTip=folder.FullName;
        Notes.Text=drafts.GetValueOrDefault(folder.FullName,"");
        Activity.Clear();Log("Checking "+folder.Name+"…");
        SetBusy(true);
        try{
            await Read(repo, true);
            try{Directory.CreateDirectory(Path.GetDirectoryName(config)!);File.WriteAllText(config,repo.Dir);
                if(!File.Exists(Saved)||!File.ReadAllLines(Saved).Contains(repo.Dir,StringComparer.OrdinalIgnoreCase))
                    File.AppendAllLines(Saved,new[]{repo.Dir});}catch(Exception ex){Log(ex.Message);}
            Log("Ready. Pull for updates or describe your changes and push.");
        }catch(Exception ex){Log(ex.Message);}
        finally{
            SetBusy(false);
#if SMOKE
            UpdateLayout();
            var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(this);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var output=File.Create("N8-preview.png");encoder.Save(output);
            Close();
#endif
        }
    }
    async void RestoreStash(object sender, RoutedEventArgs args)
    {
        if (busy || repo == null || state?.Stash == null) return;
        var selected = repo;
        var previous = state;
        SetBusy(true);
        try { await Task.Run(() => selected.RestoreStash(previous)); }
        catch (Exception ex) { Log("Stopped. " + ex.Message); }
        finally
        {
            try { await Read(selected); }
            catch (Exception ex) { Log(ex.Message); }
            SetBusy(false);
        }
    }
    async void DeleteStash(object sender, RoutedEventArgs args)
    {
        if (busy || repo == null || state?.Stash is not { } stash) return;
        var selected = repo;
        var previous = state;
        var files = string.Join("\n", stash.Files.Take(6));
        if (stash.Files.Length > 6) files += $"\n… and {stash.Files.Length - 6} more";
        if (!Confirm($"Delete the queued stash for {Path.GetFileName(selected.Dir)}?\n\n{files}\n\nThis permanently removes the saved edits from the next push. Your current working files stay in place.")) return;
        SetBusy(true);
        try { await Task.Run(() => selected.DeleteStash(previous)); }
        catch (Exception ex) { Log("Stopped. " + ex.Message); }
        finally
        {
            try { await Read(selected); }
            catch (Exception ex) { Log(ex.Message); }
            SetBusy(false);
        }
    }
    async void Stash(object sender, RoutedEventArgs args)
    {
        if (busy || repo == null || state == null) return;
        var selected = repo;
        var previous = state;
        if (!Confirm($"Stash all {previous.Files.Length} changes locally?\n\nYour next Push will include these files on whichever branch is selected then.")) return;
        SetBusy(true);
        try { await Task.Run(() => selected.Stash(previous)); }
        catch (Exception ex) { Log("Stopped. " + ex.Message); }
        finally
        {
            try { await Read(selected); }
            catch (Exception ex) { Log(ex.Message); }
            SetBusy(false);
        }
    }
    async void CreateBranch(object sender, RoutedEventArgs args)
    {
        if (busy || repo == null || state == null) return;
        var selected = repo;
        var previous = state;
        var dialog = new BranchWindow(previous, Destination.Text) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var name = dialog.BranchName;
        SetBusy(true);
        try
        {
            await Task.Run(() => selected.CreateBranch(previous, name));
        }
        catch (Exception ex) { Log("Stopped. " + ex.Message); }
        finally
        {
            try { await Read(selected); }
            catch (Exception ex) { Log(ex.Message); }
            SetBusy(false);
        }
    }
    async void ChooseBranch(object sender, SelectionChangedEventArgs args)
    {
        if (busy || repo == null || state == null || Branch.SelectedItem is not string name || name == state.Branch) return;
        var selected = repo;
        var previous = state;
        SetBusy(true);
        try
        {
            if (Confirm($"Switch from {previous.Branch} to {name}?\n\nYour local files will change to match that branch. Push and Pull will use {name}."))
            {
                await Task.Run(() => selected.SwitchBranch(previous, name));
                if (previous.Stash == null && previous.Files.Length == 0) Notes.Clear();
            }
        }
        catch (Exception ex) { Log("Stopped. " + ex.Message); }
        finally
        {
            try { await Read(selected); }
            catch (Exception ex) { Log(ex.Message); }
            SetBusy(false);
        }
    }
    async Task Read(Repo r, bool refresh = false){
        state=null;
        Branch.ItemsSource=null;Destination.Text=Ahead.Text=Files.Text=Hint.Text="";Count.Text="Changes";
        var result = await Task.Run(() =>
        {
            var current = r.Inspect();
            BranchNotice[] changes = Array.Empty<BranchNotice>();
            if (refresh && current.NotifyBranches)
            {
                try { changes = r.PollBranches(current); }
                catch (Exception ex) { Log("Using cached branches. " + ex.Message); }
            }
            var branches = r.Branches(current, refresh && !current.NotifyBranches);
            return (r.Inspect(), branches, changes);
        });
        var st=state=result.Item1;
        var label=System.Text.RegularExpressions.Regex.Replace(st.Remote,@"^(?:https?://(?:[^/]+@)?|ssh://(?:[^/]+@)?|git@)","").Replace("github.com:","github.com/").Split('?','#')[0];
        if(label.EndsWith(".git"))label=label[..^4];
        Destination.Text=label;Destination.ToolTip=label;
        Branch.ItemsSource=result.branches;
        Branch.SelectedItem=st.Branch;
        Ahead.Text=st.Pending;
        Hint.Text="Pull   •   "+st.Branch+(st.Branch=="main"?"":" + main")+"     Push   •   "+st.Alias+"/"+st.Branch;
        Count.Text="Changes   ("+st.Files.Length+")";
        Files.Text=st.Files.Length==0?"No uncommitted changes":string.Join("\n",st.Files);
        if (st.Stash is { } stash)
        {
            Count.Text += $"   •   {stash.Files.Length} stashed for next push";
            Files.Text += "\n\nStashed for next push\n" + string.Join("\n", stash.Files);
        }
        Files.ScrollToHome();
        Notify(r, result.changes);
    }
    bool Confirm(string text)=>Dispatcher.Invoke(()=>MessageBox.Show(this,text,"N8 Addon Sync",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes);
    async void Pull(object s,RoutedEventArgs e)=>await Execute(false);
    ConflictChoice ChooseConflict(PullConflict conflict) => Dispatcher.Invoke(() =>
    {
        var dialog = new ConflictWindow(conflict) { Owner = this };
        return dialog.ShowDialog() == true ? dialog.Choice : ConflictChoice.Cancel;
    });
    async void Push(object s,RoutedEventArgs e)=>await Execute(true);
    async void MergeAll(object sender, RoutedEventArgs args)
    {
        if (repo == null || state == null || busy) return;
        var selected = repo;
        var snapshot = state;
        var destination = Destination.Text;
        SetBusy(true);
        try
        {
            await Task.Run(() => selected.MergeAll(snapshot, destination, Confirm));
        }
        catch (Exception ex) { Log("Stopped. " + ex.Message); }
        finally
        {
            try { await Read(selected); }
            catch (Exception ex) { Log(ex.Message); }
            SetBusy(false);
        }
    }
    async Task Execute(bool push){
        if(repo==null||state==null||busy)return;
        var r=repo;var previous=state;var msg=Notes.Text.Trim();
        SetBusy(true);
        try{
            await Read(r);
            var st=state!;
            if(st.Branch!=previous.Branch||st.Remote!=previous.Remote){Log("Destination changed. Review it before continuing.");return;}
            if(push){
                if((st.Files.Length>0 || st.Stash!=null)&&msg==""){Log("Write your changes in the description box first.");return;}
                if(st.Stash?.Hash!=previous.Stash?.Hash || !st.Files.SequenceEqual(previous.Files)){Log("File list updated. Review the changes and click Push again.");return;}
                if ((st.Files.Length > 0 || st.Stash != null) && await Task.Run(r.NeedsIdentity))
                {
                    var identity = new IdentityWindow(Path.GetFileName(r.Dir)) { Owner = this };
                    if (identity.ShowDialog() != true) return;
                    var name = identity.AuthorName;
                    var email = identity.AuthorEmail;
                    await Task.Run(() => r.SaveIdentity(name, email));
                    Log("Saved your Git author details for this repository.");
                }
                string remote=Destination.Text;
                var action = st.Stash == null
                    ? (st.Files.Length==0?"Push existing commits":$"Commit all {st.Files.Length} listed changes and push local commits")
                    : $"Restore {st.Stash.Files.Length} stashed files, commit them with {st.Files.Length} local changes and push";
                if(!Confirm(action+" to\n"+remote+"\n\nBranch: "+st.Branch+"\n\n"+(st.Target==st.Alias+"/"+st.Branch?"This updates the default branch directly. ":"")+"Continue?"))return;
                await Task.Run(()=>r.Push(st,msg));
                Notes.Clear();
            }else await Task.Run(()=>r.Pull(st,ChooseConflict));
        }catch(OperationCanceledException ex){Log(ex.Message);}
        catch(Exception ex){Log("Stopped. "+ex.Message);}
        finally{
            try{await Read(r);}catch(Exception ex){Log(ex.Message);}
            SetBusy(false);
        }
    }
}

