using System;
using MessagePack;

public interface IAtomicSaveStorage
{
    void WriteAtomically(string path, byte[] data);
}

public static partial class SaveFileManager
{
    public static void SaveRabbitHouseAtomically(SaveData data, int slotNumber)
    {
        if (!(_storage is IAtomicSaveStorage atomic))
            throw new NotSupportedException("\u4f4f\u5b85\u306e\u5831\u916c\u306b\u5bfe\u5fdc\u3059\u308b\u4fdd\u5b58\u65b9\u5f0f\u3067\u306f\u3042\u308a\u307e\u305b\u3093\u3002");
        EnsureSaveDirectoryExists();
        string path = GetSlotFilePath(slotNumber);
        if (_storage.Exists(path)) CreateBackup(slotNumber);
        byte[] secured = SaveEncryption.CompressEncryptSign(MessagePackSerializer.Serialize(data));
        atomic.WriteAtomically(path, secured);
    }
}
