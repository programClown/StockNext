using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using StockNext.ViewModels.Pages;

namespace StockNext.Views;

public partial class FilingView : UserControl
{
    public FilingView() => InitializeComponent();

    private async void OnPickFileClick(object? sender, RoutedEventArgs e)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null || DataContext is not FilingViewModel vm)
            return;

        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择财报 PDF",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("财报 PDF")
                    {
                        Patterns = ["*.pdf"],
                        MimeTypes = ["application/pdf"]
                    }
                ]
            });
            var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (!string.IsNullOrWhiteSpace(path))
                vm.SetLocalFile(path);
        }
        catch (Exception ex)
        {
            vm.StatusText = $"选择文件失败：{ex.Message}";
        }
    }
}
