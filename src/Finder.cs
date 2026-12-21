using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Text;

namespace NotchBar
{
    class Project { public string Name, Path; public bool Android; }

    // File search through the Windows index, plus code projects found under the user's folder.
    static class Finder
    {
        static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static readonly string[] Marks = { ".git", "package.json", "settings.gradle", "settings.gradle.kts", "build.gradle", "build.gradle.kts",
            "pom.xml", "pyproject.toml", "requirements.txt", "pubspec.yaml", "CMakeLists.txt", "Cargo.toml", "go.mod" };
        static readonly string[] Skip = { "AppData", "anaconda3", "node_modules", "Links", "Searches", "Contacts", "Favorites", "Saved Games" };
        static readonly string[] Noise = { "\\node_modules\\", "\\.git\\", "\\appdata\\", "\\build\\", "\\.gradle\\", "\\__pycache__\\", "\\site-packages\\", "\\anaconda3\\" };

        public static volatile List<Project> Projects = new List<Project>();
        public static readonly string Code = FirstFile(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Microsoft VS Code\Code.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft VS Code\Code.exe"));
        public static readonly string Studio = FirstFile(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Android\Android Studio\bin\studio64.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Android Studio\bin\studio64.exe"));

        static string FirstFile(params string[] paths) { return paths.FirstOrDefault(File.Exists); }

        static IEnumerable<string> Children(string dir)
        {
            try
            {
                return new DirectoryInfo(dir).GetDirectories()
                    .Where(d => !d.Name.StartsWith(".") && (d.Attributes & (FileAttributes.Hidden | FileAttributes.ReparsePoint)) == 0 && !Skip.Contains(d.Name, StringComparer.OrdinalIgnoreCase))
                    .Select(d => d.FullName).ToList();
            }
            catch { return new List<string>(); }
        }

        static bool Add(string dir, Dictionary<string, Project> found)
        {
            if (found.ContainsKey(dir)) return true;
            if (!Marks.Any(m => File.Exists(Path.Combine(dir, m)) || Directory.Exists(Path.Combine(dir, m)))) return false;
            var p = new Project();
            p.Path = dir; p.Name = Path.GetFileName(dir);
            p.Android = File.Exists(Path.Combine(dir, @"app\src\main\AndroidManifest.xml")) ||
                ((File.Exists(Path.Combine(dir, "settings.gradle")) || File.Exists(Path.Combine(dir, "settings.gradle.kts"))) && dir.IndexOf("AndroidStudioProjects", StringComparison.OrdinalIgnoreCase) >= 0);
            found[dir] = p;
            return true;
        }

        public static void ScanProjects()
        {
            var found = new Dictionary<string, Project>(StringComparer.OrdinalIgnoreCase);
            var tops = Children(Home).Concat(Children(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)))
                .Concat(Children(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
            foreach (var d in tops)
                if (!Add(d, found)) foreach (var c in Children(d)) Add(c, found);
            Projects = found.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Returns full paths, newest first. Only folders that Windows indexes are covered.
        public static List<string> Files(string q)
        {
            var sb = new StringBuilder();
            foreach (char c in q)
            {
                if (c == '\'') sb.Append("''");
                else if (c == '%' || c == '_' || c == '[') sb.Append('[').Append(c).Append(']');
                else sb.Append(c);
            }
            var list = new List<string>();
            using (var con = new OleDbConnection("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';"))
            using (var cmd = con.CreateCommand())
            {
                con.Open();
                cmd.CommandText = "SELECT TOP 60 System.ItemPathDisplay FROM SystemIndex WHERE SCOPE='file:' AND System.FileName LIKE '%" + sb + "%' ORDER BY System.DateModified DESC";
                using (var r = cmd.ExecuteReader())
                    while (r.Read() && list.Count < 8)
                    {
                        var p = r[0] as string;
                        if (p == null || p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) continue;
                        string l = p.ToLowerInvariant();
                        if (!Noise.Any(l.Contains)) list.Add(p);
                    }
            }
            return list;
        }

        public static void OpenProject(string exe, string path)
        {
            if (exe != null) Sys.Open(exe, "\"" + path + "\"");
            else Sys.Open(path, null);
        }
    }
}
