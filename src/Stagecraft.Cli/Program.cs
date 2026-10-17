using System.Text;
using Stagecraft.Cli;

Console.OutputEncoding = new UTF8Encoding(false);
if (args.Contains("--ipc"))
{
    // The --ipc protocol is UTF-8 JSON lines in both directions (docs/ipc-protocol.md).
    Console.InputEncoding = new UTF8Encoding(false);
}
return CliApp.Run(args, Console.Out, Console.Error, new PhysicalScriptFiles());
