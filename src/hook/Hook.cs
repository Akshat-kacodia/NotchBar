using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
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
            string[] where = File.ReadAllText(Path.Combine(Path.Combine(dir, "data"), "agent.txt")).Trim().Split(' ');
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
                if (answer.Length > 0)
                {
                    var stdout = Console.OpenStandardOutput();
                    answer.Position = 0;
                    answer.CopyTo(stdout);
                    stdout.Flush();
                }
            }
        }
        catch { }      // NotchBar is closed or the request was not answered: the terminal asks instead.
        return 0;
    }
}
