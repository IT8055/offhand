namespace Offhand.App;

/// <summary>Windows file dialogs, opened on the UI thread in front of the editor.</summary>
public sealed class Dialogs(Func<Action, Task> onUiThread, Func<Form?> owner)
{
    public async Task<string?> OpenAsync(string kind)
    {
        string? path = null;
        await onUiThread(() =>
        {
            if (kind == "folder")
            {
                using var folder = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = "Choose a folder" };
                if (folder.ShowDialog(owner()) == DialogResult.OK) path = folder.SelectedPath;
                return;
            }
            using var dialog = new OpenFileDialog
            {
                Title = kind == "program" ? "Choose a program" : "Choose a file",
                Filter = kind == "program" ? "Programs (*.exe)|*.exe|All files|*.*" : "All files|*.*",
                InitialDirectory = kind == "program" ? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) : "",
            };
            if (dialog.ShowDialog(owner()) == DialogResult.OK) path = dialog.FileName;
        });
        return path;
    }

    public async Task<string?> SaveAsync(string title, string name, string filter)
    {
        string? path = null;
        await onUiThread(() =>
        {
            using var dialog = new SaveFileDialog { Title = title, FileName = name, Filter = filter };
            if (dialog.ShowDialog(owner()) == DialogResult.OK) path = dialog.FileName;
        });
        return path;
    }
}
