using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace SectionBoxManager.UI
{
    /// <summary>
    /// Small modal dialog that collects the ACC-side identifiers a zone manifest
    /// needs but the Revit model can't know on its own: the ACC project id, a
    /// display project name, and (optionally) the federated model URN. Built in
    /// code rather than XAML to keep it a single self-contained file with no
    /// Page/build-action wiring.
    /// </summary>
    public class ManifestExportDialog : Window
    {
        private readonly TextBox _projectId;
        private readonly TextBox _projectName;
        private readonly TextBox _modelUrn;

        public string AccProjectId => _projectId.Text.Trim();
        public string ProjectName  => _projectName.Text.Trim();
        public string ModelUrn     => _modelUrn.Text.Trim();

        public ManifestExportDialog(string defaultProjectName, IntPtr ownerHandle)
        {
            Title = "Export Zone Manifest";
            Width = 480;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;

            if (ownerHandle != IntPtr.Zero)
                new WindowInteropHelper(this) { Owner = ownerHandle };

            var root = new StackPanel { Margin = new Thickness(16) };

            root.Children.Add(new TextBlock
            {
                Text = "These identify the ACC project this manifest belongs to. " +
                       "ACC Datum reads them to load the matching project; the model " +
                       "URN drives clash enrichment. All coordinates are exported in " +
                       "Revit internal units (feet).",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
            });

            _projectId   = AddField(root, "ACC Project ID (required):", string.Empty);
            _projectName = AddField(root, "Project name:", defaultProjectName ?? string.Empty);
            _modelUrn    = AddField(root, "Model URN (optional):", string.Empty);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0),
            };

            var ok = new Button { Content = "Export", Width = 90, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
            ok.Click += (_, __) =>
            {
                if (string.IsNullOrWhiteSpace(_projectId.Text))
                {
                    MessageBox.Show(this,
                        "ACC Project ID is required. It's the project GUID from ACC / APS Data Management.",
                        "Export Zone Manifest", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                DialogResult = true;
            };

            var cancel = new Button { Content = "Cancel", Width = 90, IsCancel = true };

            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);

            Content = root;
        }

        private static TextBox AddField(Panel parent, string label, string value)
        {
            parent.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 2) });
            var tb = new TextBox { Text = value ?? string.Empty, Padding = new Thickness(2) };
            parent.Children.Add(tb);
            return tb;
        }
    }
}
