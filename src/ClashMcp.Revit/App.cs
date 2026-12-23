using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashMcp.Core;

namespace ClashMcp.Revit;

/// <summary>Loaded by Revit at start-up: creates the register and opens the pipe the MCP server talks to.</summary>
public sealed class App : IExternalApplication
{
    internal static ClashService? Service;
    internal static RevitBridge? Bridge;
    internal static string PipeName = Pipe.DefaultName;
    static SessionInfo? _session;
    static CancellationTokenSource? _stop;
    static readonly ChangeTracker Tracker = new();

    public Result OnStartup(UIControlledApplication application)
    {
        Log.Start(Log.DefaultPath);
        try
        {
            Result result = Start(application);
            Log.Write($"componente {BuildInfo.Version} avviato in Revit {application.ControlledApplication.VersionNumber} ({application.ControlledApplication.VersionBuild}), canale {PipeName}");
            return result;
        }
        catch (Exception e)
        {
            Log.Error("avvio del componente", e);
            throw;
        }
    }

    static Result Start(UIControlledApplication application)
    {
        Bridge = new RevitBridge();
        Service = new ClashService(new RevitModelSource(Bridge, Tracker), new RevitApprover(Bridge, Environment.UserName));
        // Each Revit has its own channel, so that two of them open together do not answer for each other.
        int pid = Environment.ProcessId;
        PipeName = Environment.GetEnvironmentVariable("CLASH_MCP_PIPE") ?? Sessions.PipeOf(pid);
        _session = new SessionInfo
        {
            Pid = pid, Pipe = PipeName, Revit = application.ControlledApplication.VersionNumber, User = Environment.UserName, Started = DateTime.UtcNow,
        };
        WriteSession(null);
        application.ViewActivated += OnViewActivated;
        application.ControlledApplication.DocumentClosed += OnDocumentClosed;
        application.ControlledApplication.DocumentChanged += Tracker.OnDocumentChanged;
        _stop = new CancellationTokenSource();
        ClashService service = Service;
        CancellationToken stop = _stop.Token;
        _ = Task.Run(() => Pipe.Host(PipeName, service, stop));

        RibbonPanel panel = application.CreateRibbonPanel("Clash-MCP");
        var button = new PushButtonData("ClashMcpStatus", "Registro\ninterferenze", typeof(App).Assembly.Location, typeof(StatusCommand).FullName)
        {
            ToolTip = "Stato del registro delle interferenze di questo modello.",
        };
        panel.AddItem(button);
        panel.AddItem(new PushButtonData("ClashMcpSelfTest", "Autoprova", typeof(App).Assembly.Location, typeof(SelfTestCommand).FullName)
        {
            ToolTip = "Controlla su questo computer che la ricerca delle interferenze funzioni. Non modifica il modello.",
        });
        panel.AddItem(new PushButtonData("ClashMcpLog", "Diario", typeof(App).Assembly.Location, typeof(LogCommand).FullName)
        {
            ToolTip = "Apre la cartella del diario di Clash-MCP: è il file da mandare a chi segue il progetto quando qualcosa non va.",
        });
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        application.ControlledApplication.DocumentChanged -= Tracker.OnDocumentChanged;
        application.ViewActivated -= OnViewActivated;
        application.ControlledApplication.DocumentClosed -= OnDocumentClosed;
        _stop?.Cancel();
        if (_session is not null) Sessions.Remove(_session.Pid);
        return Result.Succeeded;
    }

    /// <summary>Says in the file of this session which model is in front: the server shows it when several Revit are open.</summary>
    static void WriteSession(string? model)
    {
        if (_session is null) return;
        if (_session.Model == model && _session.Seen != default) return;
        _session.Model = model;
        try { Sessions.Write(_session); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("file della sessione", e);
        }
    }

    static void OnViewActivated(object? sender, Autodesk.Revit.UI.Events.ViewActivatedEventArgs e)
    {
        Document? doc = e.Document;
        WriteSession(doc is null || doc.IsFamilyDocument ? null : doc.Title);
    }

    static void OnDocumentClosed(object? sender, Autodesk.Revit.DB.Events.DocumentClosedEventArgs e)
    {
        // The model in front may now be another one, or none: the next view shown tells which.
        WriteSession(null);
    }
}

/// <summary>Shows what the register holds for the open model.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class StatusCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        ClashService? service = App.Service;
        RevitBridge? bridge = App.Bridge;
        if (service is null || bridge is null)
        {
            message = "Clash-MCP non è stato avviato.";
            return Result.Failed;
        }

        var text = new StringBuilder();
        try
        {
            // We are already on Revit's thread: the register may call the API directly.
            using (bridge.Enter(commandData.Application))
            {
                List<TestDefinition> tests = service.ListTests();
                List<Clash> open = service.Query(new ClashFilter());
                List<Rule> rules = service.ListRules();
                List<GeometryExclusion> exclusions = service.ListExclusions();

                text.AppendLine($"Test salvati: {tests.Count}");
                foreach (TestDefinition t in tests)
                    text.AppendLine($"  • {t.Name}" + (t.LastRun is null ? "  (mai eseguito)" : $"  (ultimo lancio {t.LastRun.Value.ToLocalTime():g})"));
                text.AppendLine();
                text.AppendLine($"Interferenze aperte: {open.Count(c => c.Status != ClashStatus.Approved)}");
                foreach (IGrouping<Severity, Clash> g in open.Where(c => c.Status != ClashStatus.Approved).GroupBy(c => c.Severity).OrderByDescending(g => g.Key))
                    text.AppendLine($"  • {RevitApprover.SeverityName(g.Key)}: {g.Count()}");
                text.AppendLine($"Interferenze accettate: {open.Count(c => c.Status == ClashStatus.Approved)}");
                text.AppendLine();
                text.AppendLine($"Regole approvate: {rules.Count(r => r.State == RuleState.Approved)}, in attesa: {rules.Count(r => r.State == RuleState.Proposed)}");
                text.AppendLine($"Geometrie escluse: {exclusions.Count(x => x.State == RuleState.Approved)}, in attesa: {exclusions.Count(x => x.State == RuleState.Proposed)}");
                text.AppendLine();
                text.AppendLine("Cosa chiedere adesso a Claude:");
                foreach (NextStep step in service.NextSteps())
                {
                    text.AppendLine($"  • {step.Why}");
                    text.AppendLine($"    «{step.Say}»");
                }
            }
        }
        catch (InvalidOperationException e)
        {
            text.AppendLine(e.Message);
        }
        text.AppendLine();
        text.AppendLine("Se non sai cosa chiedere, scrivi a Claude: «Da dove comincio?»");
        text.AppendLine($"Canale per l'assistente: {App.PipeName}");
        text.AppendLine($"Versione: {BuildInfo.Version}");

        new TaskDialog("Clash-MCP") { MainInstruction = "Registro delle interferenze", MainContent = text.ToString() }.Show();
        return Result.Succeeded;
    }
}

/// <summary>Opens the folder of the diary, with the file selected, so that it can be sent.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class LogCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        string? path = Log.Path;
        if (path is null || !File.Exists(path))
        {
            message = "Il diario di Clash-MCP non è stato ancora scritto.";
            return Result.Failed;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = false });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            new TaskDialog("Clash-MCP") { MainInstruction = "Diario", MainContent = path }.Show();
        }
        return Result.Succeeded;
    }
}
