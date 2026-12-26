namespace PdfTricc.Features.Editor.Services;

/// <summary>Kéo file từ Windows thả vào phần mềm.</summary>
internal static class FileDrop
{
    public static void Accept(DragEventArgs e)
    {
#if WINDOWS
        if (e.PlatformArgs?.DragEventArgs is { } args)
        {
            var isFile = args.DataView.Contains(global::Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems);
            args.AcceptedOperation = isFile
                ? global::Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy
                : global::Windows.ApplicationModel.DataTransfer.DataPackageOperation.None;
            args.Handled = true;
        }
#endif
    }

    public static async Task OpenAsync(DropEventArgs e, Func<IReadOnlyList<string>, Task> open)
    {
#if WINDOWS
        try
        {
            if (e.PlatformArgs?.DragEventArgs is not { } args
                || !args.DataView.Contains(global::Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
            {
                return;
            }

            args.Handled = true;
            var items = await args.DataView.GetStorageItemsAsync();
            if (items.Count > 0)
            {
                await open([.. items.Select(i => i.Path)]);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Kéo thả file thất bại");
        }
#else
        await Task.CompletedTask;
#endif
    }
}
