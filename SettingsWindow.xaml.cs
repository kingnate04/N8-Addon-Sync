using System.Windows;

public partial class SettingsWindow : Window
{
    public bool IgnoreDatabase => IgnoreBox.IsChecked == true;
    public bool NotifyBranches => NotifyBox.IsChecked == true;

    public SettingsWindow(string name, bool ignore, bool notify)
    {
        InitializeComponent();
        RepoName.Text = name;
        IgnoreBox.IsChecked = ignore;
        NotifyBox.IsChecked = notify;
    }

    void Save(object sender, RoutedEventArgs args) => DialogResult = true;
}
