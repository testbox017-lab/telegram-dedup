using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Dedup.App;

/// <summary>Шифрование ключей для текущего пользователя Windows (DPAPI).</summary>
public static class Dpapi
{
    public static string Protect(string s) =>
        Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));

    /// <summary>null — не расшифровалось: файл с другого ПК или от другого пользователя.</summary>
    public static string? Unprotect(string s)
    {
        try { return Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(s), null, System.Security.Cryptography.DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException) { return null; }
    }
}

/// <summary>Запуск по расписанию и вместе с Windows. Имя задачи своё: расписание версии на Python не меняется.</summary>
public static class Autorun
{
    private const string TaskName = "Telegram Dedup App", PythonTask = "Telegram Dedup";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "TelegramDedup";
    private static string Command => $"\"{Environment.ProcessPath}\" --watch";

    /// <summary>Задача из XML: выполнится и после пропуска (ПК был выключен), и разбудит ПК, и пойдёт от батареи.</summary>
    public static string Xml(TimeOnly at, string exe) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <Triggers>
            <CalendarTrigger>
              <StartBoundary>{Next(at):yyyy-MM-ddTHH:mm:ss}</StartBoundary>
              <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>
            </CalendarTrigger>
          </Triggers>
          <Principals>
            <Principal id="Author"><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <StartWhenAvailable>true</StartWhenAvailable>
            <WakeToRun>true</WakeToRun>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
          </Settings>
          <Actions Context="Author">
            <Exec>
              <Command>{System.Security.SecurityElement.Escape(exe)}</Command>
              <Arguments>--auto</Arguments>
              <WorkingDirectory>{System.Security.SecurityElement.Escape(Path.GetDirectoryName(exe))}</WorkingDirectory>
            </Exec>
          </Actions>
        </Task>
        """;

    /// <summary>Ближайший раз в будущем: прошедшее сегодня время Windows приняла бы за пропуск и запустила бы сразу.</summary>
    private static DateTime Next(TimeOnly at) => DateTime.Today.Add(at.ToTimeSpan()) is var t && t > DateTime.Now ? t : t.AddDays(1);

    public static (bool Ok, string Text) Daily(TimeOnly at)
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, Xml(at, Environment.ProcessPath!), Encoding.Unicode);
            return Schtasks("/Create", "/F", "/TN", TaskName, "/XML", file);
        }
        finally { File.Delete(file); }
    }

    public static bool HasTask() => Schtasks("/Query", "/TN", TaskName, "/XML") is (true, var xml) && xml.Contains(System.Security.SecurityElement.Escape(Environment.ProcessPath!)!, StringComparison.OrdinalIgnoreCase);
    public static bool HasPythonTask() => Schtasks("/Query", "/TN", PythonTask).Ok;
    public static (bool Ok, string Text) RemoveTask() => Schtasks("/Delete", "/F", "/TN", TaskName);

    public static bool AtLogon
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(RunName) as string == Command; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(RunName, Command);
            else k.DeleteValue(RunName, false);
        }
    }

    private static (bool Ok, string Text) Schtasks(params string[] args)
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var oem = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            var info = new ProcessStartInfo("schtasks.exe") { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = oem, StandardErrorEncoding = oem };
            foreach (var a in args) info.ArgumentList.Add(a);
            using var p = Process.Start(info)!;
            var err = p.StandardError.ReadToEndAsync();
            var text = p.StandardOutput.ReadToEnd() + err.Result;
            if (!p.WaitForExit(20_000)) return (false, "планировщик не ответил");
            return (p.ExitCode == 0, text.Trim());
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return (false, e.Message); }
    }
}

/// <summary>Просьба к Windows не засыпать, пока идёт работа. От закрытой крышки ноутбука не спасает.</summary>
public static class Sleep
{
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
    /// <summary>Вызывать всегда из одного потока: просьба живёт, пока жив поток.</summary>
    public static void Prevent(bool on) => SetThreadExecutionState(on ? 0x80000001 : 0x80000000);
}

/// <summary>Значок в трее: виден всегда, пока программа работает.</summary>
public sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripItem _stop;
    private readonly System.Drawing.Icon _still = Load("icon");
    private readonly System.Drawing.Icon[] _moving = [.. Enumerable.Range(0, 8).Select(i => Load($"busy{i}"))];
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private int _frame;

    public Tray(Shell shell)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть", null, (_, _) => shell.ShowWindow());
        _stop = menu.Items.Add("Остановить", null, (_, _) => shell.Stop());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => shell.Quit());
        menu.Opening += (_, _) => _stop.Enabled = shell.Busy;
        _icon = new() { Icon = _still, Text = Program.Title, ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) shell.ShowWindow(); };
        _icon.BalloonTipClicked += (_, _) => shell.ShowWindow();
        _timer.Tick += (_, _) =>
        {
            var next = shell.Working ? _moving[_frame++ % _moving.Length] : _still;
            if (_icon.Icon != next) _icon.Icon = next;
        };
        _timer.Start();
    }

    private static System.Drawing.Icon Load(string name)
    {
        using var s = Application.GetResourceStream(new Uri($"pack://application:,,,/TelegramDedup;component/{name}.ico")).Stream;
        return new(s, Forms.SystemInformation.SmallIconSize);
    }

    public void Say(string text) => _icon.ShowBalloonTip(8000, Program.Title, text.Length > 250 ? text[..249] + "…" : text, Forms.ToolTipIcon.None);
    public void Tip(string text) => _icon.Text = text.Length > 120 ? text[..119] + "…" : text;

    public void Dispose()
    {
        _timer.Stop();
        _icon.Visible = false;
        _icon.Dispose();
    }
}
