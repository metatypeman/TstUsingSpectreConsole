using System.Collections.Concurrent;
using System.Text;
using Spectre.Console;

namespace MyFakeCLI
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            ShowCopyrightSplash(durationMs: 2200);

            var logs = new ConcurrentQueue<string>();

            var fileLogs = new ConcurrentQueue<string>();
            const string logFilePath = "console-activity.log";
            using var logSignal = new AutoResetEvent(false);

            var inputBuffer = new StringBuilder();
            var state = new AppState(delayMs: 500, isPaused: 0, commandMode: 0);
            using var cts = new CancellationTokenSource();

            void PushLog(string message)
            {
                var plainTimestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                var plainText = Markup.Remove(message);

                logs.Enqueue($"[grey]{DateTime.Now:HH:mm:ss.fff}[/] {message}");
                while (logs.Count > 14)
                {
                    logs.TryDequeue(out _);
                }

                fileLogs.Enqueue($"{plainTimestamp} {plainText}");
                logSignal.Set();
            }

            PushLog("[cyan]Started. Press ':' to enter a command or 'p' to pause.[/]");

            var logWriterThread = new Thread(() => RunLogWriter(fileLogs, logFilePath, logSignal, cts.Token))
            {
                IsBackground = true,
                Name = "FileLogWriter"
            };
            logWriterThread.Start();

            // Background worker: its interval can be changed on the fly via the "rate <ms>" command
            var workerThread = new Thread(() => RunWorker(state, cts.Token, PushLog))
            {
                IsBackground = true,
                Name = "BackgroundWorker"
            };
            workerThread.Start();


            try
            {
                AnsiConsole.Live(BuildLayout(logs.ToArray(), state, ""))
                    .AutoClear(false)
                    .Start(ctx =>
                    {
                        while (!cts.Token.IsCancellationRequested)
                        {
                            if (!Console.IsInputRedirected)
                            {
                                while (Console.KeyAvailable)
                                {
                                    var key = Console.ReadKey(intercept: true);
                                    HandleKey(key, state, inputBuffer, logs, PushLog, cts);
                                }
                            }

                            ctx.UpdateTarget(BuildLayout(logs.ToArray(), state, inputBuffer.ToString()));
                            Thread.Sleep(50);
                        }
                    });
            }
            finally
            {
                cts.Cancel();
                logSignal.Set();
                workerThread.Join(TimeSpan.FromSeconds(2));
                logWriterThread.Join(TimeSpan.FromSeconds(2));
            }
        }

        private static void ShowCopyrightSplash(int durationMs = 2000)
        {
            AnsiConsole.Clear();

            var title = new FigletText("SymOntoClay CLI")
                .Centered()
                .Color(Color.Cyan1);

            var body = new Markup(
                "[bold white]SymOntoClay CLI[/] [grey]v1.0.0[/]\n" +
                "[grey]Copyright (c) 2026 Sergiy Tolkachov. All rights reserved.[/]\n" +
                "[dim]Simulated execution stream & interactive command console[/]\n\n" +
                "[grey]Press any key to continue...[/]")
                .Centered();

            var content = new Rows(
                title,
                new Rule().RuleStyle("grey"),
                body);

            var panel = new Panel(Align.Center(content, VerticalAlignment.Middle))
                .Border(BoxBorder.Rounded)
                .BorderColor(Color.Cyan1)
                .Padding(2, 1)
                .Expand();

            AnsiConsole.Write(panel);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < durationMs)
            {
                if (!Console.IsInputRedirected && Console.KeyAvailable)
                {
                    Console.ReadKey(intercept: true);
                    break;
                }

                Thread.Sleep(50);
            }

            AnsiConsole.Clear();
        }

        private static void RunWorker(AppState state, CancellationToken token, Action<string> pushLog)
        {
            long tick = 0;

            while (!token.IsCancellationRequested)
            {
                int currentDelay = Volatile.Read(ref state.DelayMs);
                bool paused = Volatile.Read(ref state.IsPaused) == 1;

                if (!paused)
                {
                    tick++;
                    pushLog($"Processed item #{tick} (interval {currentDelay} ms)");
                }

                int remainingMs = Math.Max(50, currentDelay);
                while (remainingMs > 0 && !token.IsCancellationRequested)
                {
                    int step = Math.Min(50, remainingMs);
                    Thread.Sleep(step);
                    remainingMs -= step;
                }
            }
        }

        private static void HandleKey(
            ConsoleKeyInfo key,
            AppState state,
            StringBuilder inputBuffer,
            ConcurrentQueue<string> logs,
            Action<string> pushLog,
            CancellationTokenSource cts)
        {
            bool isCommandMode = Volatile.Read(ref state.CommandMode) == 1;

            if (!isCommandMode)
            {
                // Hotkey mode
                if (key.Key == ConsoleKey.Oem1 || key.Key == ConsoleKey.Oem2 || key.KeyChar is ':' or '/')
                {
                    inputBuffer.Clear();
                    Volatile.Write(ref state.CommandMode, 1);
                    return;
                }

                switch (char.ToLowerInvariant(key.KeyChar))
                {
                    case 'p':
                        TogglePause(state, pushLog);
                        break;
                    case 'c':
                        logs.Clear();
                        pushLog("[grey]Logs cleared[/]");
                        break;
                    case 'q':
                        pushLog("[yellow]Shutting down...[/]");
                        cts.Cancel();
                        break;
                }

                return;
            }

            // Command input mode
            switch (key.Key)
            {
                case ConsoleKey.Escape:
                    inputBuffer.Clear();
                    Volatile.Write(ref state.CommandMode, 0);
                    break;

                case ConsoleKey.Enter:
                    var rawCommand = inputBuffer.ToString().Trim();
                    inputBuffer.Clear();
                    Volatile.Write(ref state.CommandMode, 0);
                    ExecuteCommand(rawCommand, state, logs, pushLog, cts);
                    break;

                case ConsoleKey.Backspace:
                    if (inputBuffer.Length > 0)
                    {
                        inputBuffer.Length--;
                    }
                    break;

                default:
                    if (!char.IsControl(key.KeyChar))
                    {
                        inputBuffer.Append(key.KeyChar);
                    }
                    break;
            }
        }

        private static void TogglePause(AppState state, Action<string> pushLog)
        {
            int next = Volatile.Read(ref state.IsPaused) == 1 ? 0 : 1;
            Volatile.Write(ref state.IsPaused, next);
            pushLog(next == 1 ? "[yellow]Paused[/]" : "[green]Resumed[/]");
        }

        private static void ExecuteCommand(
            string command,
            AppState state,
            ConcurrentQueue<string> logs,
            Action<string> pushLog,
            CancellationTokenSource cts)
        {
            if (string.IsNullOrWhiteSpace(command))
                return;

            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var verb = parts[0].ToLowerInvariant();

            switch (verb)
            {
                case "pause":
                    Volatile.Write(ref state.IsPaused, 1);
                    pushLog("[yellow]Paused[/]");
                    break;

                case "resume":
                    Volatile.Write(ref state.IsPaused, 0);
                    pushLog("[green]Resumed[/]");
                    break;

                case "rate" when parts.Length == 2 && int.TryParse(parts[1], out int ms) && ms >= 50:
                    Volatile.Write(ref state.DelayMs, ms);
                    pushLog($"[green]New interval:[/] {ms} ms");
                    break;

                case "clear":
                    logs.Clear();
                    pushLog("[grey]Logs cleared[/]");
                    break;

                case "quit" or "exit":
                    pushLog("[yellow]Stopping by command...[/]");
                    cts.Cancel();
                    break;

                default:
                    pushLog($"[red]Unknown command:[/] {Markup.Escape(command)}");
                    break;
            }
        }

        private static Layout BuildLayout(string[] recentLogs, AppState state, string currentInput)
        {
            bool paused = Volatile.Read(ref state.IsPaused) == 1;
            bool cmdMode = Volatile.Read(ref state.CommandMode) == 1;
            int delay = Volatile.Read(ref state.DelayMs);

            var statusLine = paused
                ? $"[yellow]STATUS: PAUSED[/] | Interval: {delay} ms"
                : $"[green]STATUS: RUNNING[/] | Interval: {delay} ms";

            var logBody = recentLogs.Length > 0
                ? string.Join("\n", recentLogs)
                : "[grey]No entries[/]";

            var logPanel = new Panel($"{statusLine}\n\n{logBody}")
                .Header(" Execution Stream ")
                .Expand();

            var inputText = cmdMode
                ? $"[yellow]:[/]{Markup.Escape(currentInput)}[invert] [/]  [grey](Enter — execute, Esc — cancel)[/]"
                : "[grey]Hotkeys:[/] [b]p[/] pause · [b]c[/] clear · [b]:[/] command · [b]q[/] quit";

            var inputPanel = new Panel(inputText)
                .Header(cmdMode ? " Command Input " : " Controls ");

            var layout = new Layout("root")
                .SplitRows(
                    new Layout("logs").Ratio(5),
                    new Layout("input").Size(3));

            layout["logs"].Update(logPanel);
            layout["input"].Update(inputPanel);

            return layout;
        }

        private static void RunLogWriter(
            ConcurrentQueue<string> fileLogs,
            string filePath,
            EventWaitHandle signal,
            CancellationToken token)
        {
            using var writer = new StreamWriter(filePath, append: true, Encoding.UTF8)
            {
                AutoFlush = true
            };

            WaitHandle[] handles = [signal, token.WaitHandle];

            while (true)
            {
                while (fileLogs.TryDequeue(out var line))
                {
                    writer.WriteLine(line);
                }

                if (token.IsCancellationRequested && fileLogs.IsEmpty)
                {
                    break;
                }

                WaitHandle.WaitAny(handles, 200);
            }
        }

        private sealed class AppState(int delayMs, int isPaused, int commandMode)
        {
            public int DelayMs = delayMs;
            public int IsPaused = isPaused;
            public int CommandMode = commandMode;
        }
    }
}