using System;
using System.IO;
using System.Threading.Tasks;

/// <summary>
/// ISaveStorage のローカルファイルシステム実装
/// Steam Cloud 実装時はこのクラスを差し替える
/// </summary>
public class LocalFileStorage : ISaveStorage, IAtomicSaveStorage
{
    public async Task WriteAsync(string path, byte[] data)
    {
        // 一時ファイルへ書き込んでからアトミックに置換する。
        // 書き込み途中でクラッシュしても本体ファイルが破損せず、直前の正常な内容が残る。
        // ⚠️ 一時ファイル名は固定なので、同じ path へ WriteAsync が2本同時に来ると奪い合う。
        //    現状は呼び出し側（SaveManager の _slotWriteChain / _configWriteChain）が
        //    ファイルごとに直列化しているので起きない。新しい書き込み経路を足すときは、
        //    必ずどちらかのチェーンに載せること。
        string tempPath = path + ".tmp";
        await File.WriteAllBytesAsync(tempPath, data);

        try
        {
            if (File.Exists(path))
                File.Replace(tempPath, path, null);
            else
                File.Move(tempPath, path);
        }
        catch (Exception)
        {
            // アトミック置換に失敗した場合（ウイルス対策ソフトのロック等）は
            // 直接上書きにフォールバックし、保存自体が失われるのを防ぐ。
            await File.WriteAllBytesAsync(path, data);
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* 一時ファイル削除失敗は無視 */ }
            }
        }
    }

    public async Task<byte[]> ReadAsync(string path)
    {
        return await File.ReadAllBytesAsync(path);
    }

    public void Write(string path, byte[] data)
    {
        File.WriteAllBytes(path, data);
    }

    public void WriteAtomically(string path, byte[] data)
    {
        string temporary = path + ".rabbit-" + System.Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, data);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                try { File.Delete(temporary); } catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
    }

    public byte[] Read(string path)
    {
        return File.ReadAllBytes(path);
    }

    public bool Exists(string path)
    {
        return File.Exists(path);
    }

    public void Delete(string path)
    {
        File.Delete(path);
    }

    public void Move(string sourcePath, string destPath)
    {
        Directory.Move(sourcePath, destPath);
    }

    public string[] GetFiles(string directory, string searchPattern)
    {
        return Directory.GetFiles(directory, searchPattern);
    }

    public void CreateDirectory(string path)
    {
        Directory.CreateDirectory(path);
    }

    public bool DirectoryExists(string path)
    {
        return Directory.Exists(path);
    }

    public void DeleteDirectory(string path, bool recursive)
    {
        Directory.Delete(path, recursive);
    }

    public string[] GetDirectories(string path)
    {
        return Directory.GetDirectories(path);
    }
}
