using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ClearMyWindows.Core.Localization;
using ClearMyWindows.Core.Safety;

namespace ClearMyWindows.App.Windows;

public partial class ExclusionsWindow : Window
{
    private readonly ExclusionStore _store;

    public bool Changed { get; private set; }

    public ExclusionsWindow(ExclusionStore store)
    {
        InitializeComponent();
        _store = store;
        UpdateLocalizedFooter();
        AppLocalizer.Instance.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => AppLocalizer.Instance.LanguageChanged -= OnLanguageChanged;
        MouseLeftButtonDown += (_, _) =>
        {
            try { DragMove(); } catch { }
        };
        RefreshRules();
    }

    private void OnLanguageChanged(string _) => UpdateLocalizedFooter();

    private void UpdateLocalizedFooter()
    {
        StorageLocationText.Text = AppLocalizer.Instance.Format("Excl_SavedInFormat", _store.StorageFilePath);
    }

    private void RefreshRules()
    {
        IReadOnlyList<ExclusionRule> all = _store.GetAll();
        RulesListControl.ItemsSource = all;
        EmptyHintText.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        OpenFolderDialog dialog = new()
        {
            Title = AppLocalizer.Instance["Excl_DialogTitle"]
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            PathInputBox.Text = dialog.FolderName;
        }
    }

    private void OnAddPathClick(object sender, RoutedEventArgs e)
    {
        string candidate = PathInputBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return;
        }

        if (_store.Add(candidate, "User exclusion"))
        {
            Changed = true;
            PathInputBox.Text = string.Empty;
            RefreshRules();
        }
    }

    private void OnRemoveRuleClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path } && _store.Remove(path))
        {
            Changed = true;
            RefreshRules();
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
