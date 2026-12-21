using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace SpaceShift.Core.Elevation;

/// <summary>
/// Starts the elevated helper (one administrator prompt) and connects to it. The app owns the pipe:
/// only this user and administrators may open it, never over the network, and the app checks that
/// the program that connected is the helper it just started.
/// </summary>
public static class HelperLauncher
{
    public static async Task<HelperConnection> StartAsync(string helperPath, CancellationToken ct = default)
    {
        var pipeName = "SpaceShift-" + Guid.NewGuid().ToString("N");
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        var security = new PipeSecurity();
        var me = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("No user identity.");
        security.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));

        var server = NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
        Process process;
        try
        {
            process = Process.Start(new ProcessStartInfo(helperPath, $"--pipe {pipeName} --token {token}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            }) ?? throw new HelperException("The helper didn't start.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            await server.DisposeAsync();
            throw new HelperDeclinedException();
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            await server.WaitForConnectionAsync(timeout.Token);
            if (HelperTrust.ClientProcessId(server.SafePipeHandle) != process.Id)
                throw new HelperException("A different program tried to connect as the helper.");
            return await HelperConnection.OpenAsync(server, token, timeout.Token, process);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await server.DisposeAsync();
            process.Dispose();
            throw new HelperException("The helper didn't connect in time.");
        }
        catch
        {
            await server.DisposeAsync();
            process.Dispose();
            throw;
        }
    }
}
