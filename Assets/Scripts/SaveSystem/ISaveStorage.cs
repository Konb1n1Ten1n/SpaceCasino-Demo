using System.Threading.Tasks;

/// <summary>
/// ファイルI/Oの抽象インターフェース
/// ローカルストレージおよびSteam Cloud（ISteamRemoteStorage）への切り替えを見据えた設計
/// </summary>
public interface ISaveStorage
{
    Task WriteAsync(string path, byte[] data);
    Task<byte[]> ReadAsync(string path);
    void Write(string path, byte[] data);
    byte[] Read(string path);
    bool Exists(string path);
    void Delete(string path);
    void Move(string sourcePath, string destPath);
    string[] GetFiles(string directory, string searchPattern);
    void CreateDirectory(string path);
    bool DirectoryExists(string path);
    void DeleteDirectory(string path, bool recursive);
    string[] GetDirectories(string path);
}
