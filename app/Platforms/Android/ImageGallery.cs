using Android.Content;
using Android.Provider;

namespace WaveEye.Platforms.Android;

/// <summary>
/// 만든 이미지를 휴대폰 사진첩(Pictures/WaveEye)에 저장한다(결과지 공유의 [이미지 저장]).
///   - 안드로이드 10 이상: MediaStore에 새 사진으로 넣는다. 앱이 만든 사진이라 권한이 필요 없다.
///   - 안드로이드 9 이하: 사진 폴더에 파일을 쓰고 사진첩이 알도록 알린다. 이때만 저장 권한(WRITE_EXTERNAL_STORAGE)이 필요하다.
/// </summary>
public static class ImageGallery
{
    const string Folder = "WaveEye";

    public static void SavePng(string sourcePath, string displayName)
    {
        var context = global::Android.App.Application.Context;
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var resolver = context.ContentResolver!;
            var values = new ContentValues();
            values.Put(MediaStore.IMediaColumns.DisplayName, displayName);
            values.Put(MediaStore.IMediaColumns.MimeType, "image/png");
            var pictures = global::Android.OS.Environment.DirectoryPictures;   // "Pictures"
            values.Put(MediaStore.IMediaColumns.RelativePath, pictures + "/" + Folder);
            values.Put(MediaStore.IMediaColumns.IsPending, 1);   // 다 쓸 때까지 사진첩에 보이지 않게
            var uri = resolver.Insert(MediaStore.Images.Media.ExternalContentUri!, values)
                      ?? throw new IOException("사진첩에 새 항목을 만들지 못했어요.");
            try
            {
                using (var output = resolver.OpenOutputStream(uri) ?? throw new IOException("사진첩 파일을 열지 못했어요."))
                using (var input = File.OpenRead(sourcePath))
                    input.CopyTo(output);
                var done = new ContentValues();
                done.Put(MediaStore.IMediaColumns.IsPending, 0);
                resolver.Update(uri, done, null, null);
            }
            catch
            {
                resolver.Delete(uri, null, null);   // 반쯤 쓴 항목이 남지 않게
                throw;
            }
        }
        else
        {
#pragma warning disable CA1422 // 안드로이드 9 이하 전용 경로
            var pictures = global::Android.OS.Environment.GetExternalStoragePublicDirectory(global::Android.OS.Environment.DirectoryPictures)!.AbsolutePath;
#pragma warning restore CA1422
            var dir = Path.Combine(pictures, Folder);
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, displayName);
            File.Copy(sourcePath, target, overwrite: true);
            global::Android.Media.MediaScannerConnection.ScanFile(context, new[] { target }, new[] { "image/png" }, null);
        }
    }
}
