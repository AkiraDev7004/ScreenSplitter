// Files: locked, nodisplay, noperm, confuse (fails once), exit (contains an exit code), starts (one line per start)
string dir = Environment.GetEnvironmentVariable("FAKE_ENGINE_DIR")!;
bool Has(string f) => File.Exists(Path.Combine(dir, f));
int Error(string code, int exit) { Console.WriteLine($$"""{"event":"error","code":"{{code}}","message":"{{code}}"}"""); return exit; }

switch (args[0])
{
    case "locked": return Has("locked") ? 11 : 0;
    case "permission": return Has("noperm") ? 3 : 0;
    case "list":
        Console.WriteLine(Has("nodisplay") ? "[]" : """[{"id":1,"uuid":"TV-1","name":"TV","x":0,"y":0,"width":3840,"height":2160,"scale":2,"refreshHz":60,"primary":true,"millimetersPerPixel":0.4}]""");
        return 0;
    case "run":
        using (var starts = new FileStream(Path.Combine(dir, "starts"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) starts.Write("x\n"u8);
        if (Has("locked")) return Error("locked", 11);
        if (Has("nodisplay")) return Error("displayGone", 10);
        if (Has("confuse")) { File.Delete(Path.Combine(dir, "confuse")); return Error("capture", 6); }
        Console.WriteLine("""{"event":"ready"}""");
        var stdin = Task.Run(() => { while (Console.ReadLine() != null) { } });
        while (!stdin.IsCompleted)
        {
            string exit = Path.Combine(dir, "exit");
            if (File.Exists(exit)) { int code = int.Parse(File.ReadAllText(exit)); File.Delete(exit); return code; }
            if (Has("locked")) return 11;
            if (Has("nodisplay")) return 10;
            Thread.Sleep(20);
        }
        return 0;
}
return 1;
