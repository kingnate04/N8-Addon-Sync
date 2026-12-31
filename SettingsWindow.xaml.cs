using System.Windows;

public partial class SettingsWindow : Window
{
    public bool IgnoreDatabase => IgnoreBox.IsChecked == true;

    public SettingsWindow(string name, bool ignore)
    {
        InitializeComponent();
        RepoName.Text = name;
        IgnoreBox.IsChecked = ignore;
    }

    void Save(object sender, RoutedEventArgs args) => DialogResult = true;
}
