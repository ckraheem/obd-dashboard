using Android.Content;
using Android.Provider;

namespace OdbDashboard.App.Services;

public static partial class CrashLog
{
    /// <summary>Writes (or overwrites) Download/odb-dashboard-crash.txt through MediaStore — no permission needed on Android 10+.</summary>
    static partial void ExportToDownloads(string text)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
            return;
        var resolver = Android.App.Application.Context.ContentResolver;
        if (resolver is null)
            return;

        var values = new ContentValues();
        values.Put(MediaStore.IMediaColumns.DisplayName, "odb-dashboard-crash.txt");
        values.Put(MediaStore.IMediaColumns.MimeType, "text/plain");
        values.Put(MediaStore.IMediaColumns.RelativePath, Android.OS.Environment.DirectoryDownloads);

        var uri = resolver.Insert(MediaStore.Downloads.ExternalContentUri!, values);
        if (uri is null)
            return;
        using var stream = resolver.OpenOutputStream(uri);
        if (stream is null)
            return;
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
