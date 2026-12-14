using Glance.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// OpenCV's Media Foundation backend can take 5-10 s to open many webcams with hardware transforms on.
Environment.SetEnvironmentVariable("OPENCV_VIDEOIO_MSMF_ENABLE_HW_TRANSFORMS", "0");

// "GlanceService.exe --wipe" is run by the uninstaller: forget the password and all face data.
if (args.Contains("--wipe"))
{
    try { new LsaCredentialVault().Clear(); } catch { }
    try { if (Directory.Exists(Paths.DataDir)) Directory.Delete(Paths.DataDir, recursive: true); } catch { }
    return 0;
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = "GlanceService");
builder.Services.AddHostedService<GlanceWorker>();
builder.Build().Run();
return 0;
