using System.IO.Pipes;

namespace ParentalControl.Core;

// Client for the service's pipe. Requests are two lines; the answer is "OK" or "FAIL <message>".
// "minutes / password" gives extra time; "UPDATE / (empty)" installs the waiting update (admins only).
public static class ServicePipe
{
    public const string Name = "ParentalControl.Grant";

    public static async Task<string> SendAsync(string line1, string line2, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(cts.Token);
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await writer.WriteLineAsync(line1);
        await writer.WriteLineAsync(line2);
        return await reader.ReadLineAsync(cts.Token) ?? "";
    }
}
