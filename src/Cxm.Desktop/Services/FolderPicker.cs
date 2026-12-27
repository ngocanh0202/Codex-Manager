using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Cxm.Desktop.Services;

public sealed class FolderPicker
{
    /// <summary>Null when the user cancels.</summary>
    public async Task<string?> PickAsync()
    {
        var window = (Microsoft.UI.Xaml.Window)Application.Current!.Windows[0].Handler!.PlatformView!;
        var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        return (await picker.PickSingleFolderAsync())?.Path;
    }
}
