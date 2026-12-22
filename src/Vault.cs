using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace NotchBar
{
    // Locks saved notes, plans, pins and settings to this Windows account (Windows' own DPAPI protection),
    // so other accounts on the same PC cannot read them, even if NotchBar sits in a shared folder.
    // Files saved by older versions are read as they are, and locked the next time they are saved.
    static class Vault
    {
        static readonly byte[] Mark = Encoding.ASCII.GetBytes("NBV1");
        static readonly byte[] Extra = Encoding.ASCII.GetBytes("NotchBar");

        public static byte[] Lock(byte[] plain)
        {
            byte[] locked = ProtectedData.Protect(plain, Extra, DataProtectionScope.CurrentUser);
            var all = new byte[Mark.Length + locked.Length];
            Buffer.BlockCopy(Mark, 0, all, 0, Mark.Length);
            Buffer.BlockCopy(locked, 0, all, Mark.Length, locked.Length);
            return all;
        }

        public static bool IsLocked(byte[] data)
        {
            if (data == null || data.Length < Mark.Length) return false;
            for (int i = 0; i < Mark.Length; i++) if (data[i] != Mark[i]) return false;
            return true;
        }

        public static byte[] Open(byte[] data)
        {
            if (!IsLocked(data)) return data;
            var locked = new byte[data.Length - Mark.Length];
            Buffer.BlockCopy(data, Mark.Length, locked, 0, locked.Length);
            return ProtectedData.Unprotect(locked, Extra, DataProtectionScope.CurrentUser);
        }

        public static string OpenText(byte[] data)
        {
            return Encoding.UTF8.GetString(Open(data)).TrimStart('\uFEFF');
        }

        // Writes next to the file first, so a crash halfway never leaves a broken file behind.
        public static void Save(string path, byte[] plain)
        {
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, Lock(plain));
            File.Copy(tmp, path, true);
            File.Delete(tmp);
        }
    }
}
