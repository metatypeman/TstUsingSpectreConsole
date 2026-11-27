using Spectre.Console;

namespace TstSandBox
{
    internal class Program
    {
        static void Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            // Checking whether the terminal supports full Unicode
            bool isUnicodeSupported = AnsiConsole.Profile.Capabilities.Unicode;

            string pauseIcon = isUnicodeSupported ? "▌▌" : "||";
            string playIcon = isUnicodeSupported ? "►" : ">";
            string stopIcon = isUnicodeSupported ? "■" : "X";

            AnsiConsole.MarkupLine($"\n[bold yellow]{pauseIcon} Pausing engine and saving state...[/]");
            AnsiConsole.MarkupLine($"[bold green]{playIcon} Work resumed[/]");
            AnsiConsole.MarkupLine($"[bold red]{stopIcon} Stopping...[/]");

            Console.ReadLine();
        }
    }
}
