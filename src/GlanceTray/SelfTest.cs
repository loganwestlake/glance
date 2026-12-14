using System;
using System.IO;
using System.Linq;
using Glance.Core;

namespace Glance.Tray;

/// <summary>
/// "GlanceTray.exe --selftest &lt;result-file&gt;": exercises the same service calls setup makes (status, save face
/// data, reset) without any window, and writes PASS/FAIL lines to the file. Used by CI, run as a standard user.
/// </summary>
static class SelfTest
{
    public static int Run(string resultFile)
    {
        var log = new System.Text.StringBuilder();
        bool ok = true;
        void Check(string name, bool pass, string detail = "")
        {
            ok &= pass;
            log.AppendLine($"{(pass ? "PASS" : "FAIL")} {name} {detail}".TrimEnd());
        }

        log.AppendLine($"user {Environment.UserDomainName}\\{Environment.UserName}");
        var status = ControlClient.GetStatusAsync().GetAwaiter().GetResult();
        Check("status", status is not null, ControlClient.LastProblem);

        var rng = new Random(1);
        var embeddings = Enumerable.Range(0, 3).Select(_ => Enumerable.Range(0, 128).Select(_ => (float)rng.NextDouble()).ToArray()).ToArray();
        var save = ControlClient.SaveTemplatesAsync(new SaveTemplatesBody(Appearances.Default, embeddings)).GetAwaiter().GetResult();
        Check("save", save is { Ok: true }, save is null ? ControlClient.LastProblem : save.Error ?? "");

        var after = ControlClient.GetStatusAsync().GetAwaiter().GetResult();
        Check("saved", after?.Appearances.Contains(Appearances.Default) == true);

        var reset = ControlClient.ResetAsync().GetAwaiter().GetResult();
        Check("reset", reset is { Ok: true }, reset is null ? ControlClient.LastProblem : reset.Error ?? "");

        log.AppendLine(ok ? "RESULT PASS" : "RESULT FAIL");
        File.WriteAllText(resultFile, log.ToString());
        return ok ? 0 : 1;
    }
}
