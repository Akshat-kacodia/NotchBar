using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

// Claude Code runs this when an agent needs permission. It passes the request to NotchBar
// and prints NotchBar's answer. Printing nothing makes Claude Code ask in the terminal as usual.
static class Hook
{
    static int Main()
    {
        try
        {
            var stdin = Console.OpenStandardInput();
            var input = new MemoryStream();
            stdin.CopyTo(input);
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string[] where = Encoding.ASCII.GetString(Open(File.ReadAllBytes(Path.Combine(Path.Combine(dir, "data"), "agent.txt")))).Trim().Split(' ');
            using (var client = new TcpClient())
            {
                client.Connect(IPAddress.Loopback, int.Parse(where[0]));
                var net = client.GetStream();
                // The connection stays open while waiting: closing it tells NotchBar the request was dropped.
                byte[] head = Encoding.UTF8.GetBytes("NOTCHBAR1 " + where[1] + " " + input.Length + "\n");
                net.Write(head, 0, head.Length);
                input.Position = 0;
                input.CopyTo(net);
                var answer = new MemoryStream();
                net.CopyTo(answer);
                // Anything else could be listening on that port if NotchBar stopped, so pass on
                // only an answer that starts with the secret, which only NotchBar knows.
                byte[] all = answer.ToArray(), proof = Encoding.UTF8.GetBytes("NOTCHBAR1 " + where[1] + "\n");
                if (all.Length > proof.Length && Starts(all, proof))
                {
                    var stdout = Console.OpenStandardOutput();
                    stdout.Write(all, proof.Length, all.Length - proof.Length);
                    stdout.Flush();
                }
            }
        }
        catch { }      // NotchBar is closed or the request was not answered: the terminal asks instead.
        return 0;
    }

    // NotchBar locks this file to the Windows account (see Vault.cs); older versions wrote it as plain text.
    static byte[] Open(byte[] data)
    {
        byte[] mark = Encoding.ASCII.GetBytes("NBV1");
        if (data.Length < mark.Length || !Starts(data, mark)) return data;
        var locked = new byte[data.Length - mark.Length];
        Buffer.BlockCopy(data, mark.Length, locked, 0, locked.Length);
        return ProtectedData.Unprotect(locked, Encoding.ASCII.GetBytes("NotchBar"), DataProtectionScope.CurrentUser);
    }

    static bool Starts(byte[] data, byte[] prefix)
    {
        for (int i = 0; i < prefix.Length; i++) if (data[i] != prefix[i]) return false;
        return true;
    }
}
