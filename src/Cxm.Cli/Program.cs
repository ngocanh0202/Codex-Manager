using System.Text;
using Cxm.Cli;
using Cxm.Core;
using Cxm.Core.Codex;
using Cxm.Core.Storage;

Console.OutputEncoding = Encoding.UTF8;
var services = CxmServices.Create(CxmPaths.FromEnvironment(), CodexLocator.FromEnvironment(), () => new ConsoleHost());
return await new CliApp(services, Console.In, Console.Out, Console.Error, Environment.CurrentDirectory).RunAsync(args, CancellationToken.None);
