using System.Text;
using Stagecraft.Cli;

Console.OutputEncoding = new UTF8Encoding(false);
return CliApp.Run(args, Console.Out, Console.Error, new PhysicalScriptFiles());
