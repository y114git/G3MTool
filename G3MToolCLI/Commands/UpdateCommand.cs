using System.CommandLine;
using G3MToolCLI.Services.Application;
using G3MToolCLI.Services.Updates;

namespace G3MToolCLI.Commands;

internal static class UpdateCommand
{
    public static Command Create()
    {
        var check = new Option<bool>("--check") { Description = "Check only, without installing." };
        var prerelease = new Option<bool>("--prerelease") { Description = "Include prereleases." };
        var yes = new Option<bool>("--yes", ["-y"]) { Description = "Install without asking." };
        var command = new Command("update", "Check GitHub for a newer G3MTool CLI and install it.") { check, prerelease, yes };
        command.SetAction(async result =>
        {
            if (!SemVer.TryParse(AppVersionService.Version, out var current)) throw new InvalidOperationException("Unknown CLI version.");
            UpdateInstaller.CleanUp();
            using var http = UpdateFeed.Client();
            var offer = await UpdateFeed.GitHub("CLI").CheckAsync(http, current, result.GetValue(prerelease), UpdateFeed.CurrentOs, UpdateFeed.CurrentArch, Program.Cancellation);
            var installed = false;
            if (offer is not null && !result.GetValue(check))
            {
                var install = result.GetValue(yes);
                if (!install && !Program.JsonOutput)
                {
                    Console.Write($"Update G3MTool CLI from {current} to {offer.Version}? [y/N] ");
                    var answer = (await Console.In.ReadLineAsync(Program.Cancellation))?.Trim();
                    install = string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) || string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase);
                }
                if (install)
                {
                    if (UpdateFeed.CurrentOs == "Android") throw new InvalidOperationException($"Download and unpack the Termux update from {offer.Url}.");
                    await UpdateInstaller.InstallAsync(http, offer, false, cancellationToken: Program.Cancellation);
                    installed = true;
                }
            }
            if (Program.JsonOutput)
                PatchCommand.WriteJson(new { success = true, command = "update", current = current.ToString(), available = offer?.Version.ToString(), installed });
            else
                Console.WriteLine(offer is null ? $"G3MTool CLI {current} is up to date." : installed ? $"Installed G3MTool CLI {offer.Version}." : $"G3MTool CLI {offer.Version} is available.");
        });
        return command;
    }
}
