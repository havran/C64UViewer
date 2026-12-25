using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace C64UViewer.Services;

/// <summary>Gets palettes from firmware that does not send them with the video stream (before 3.16).</summary>
public static partial class UltimatePaletteReader
{
    private const string PaletteDirectory = "/flash/data"; // DATA_DIRECTORY in u64_config.h
    private const int MaxFileSize = 8192;

    // Ultimate Command Interface registers on the cartridge bus
    private const int UciControl = 0xDF1C; // reads as status
    private const int UciCommand = 0xDF1D; // reads as identification
    private const byte UciIdentification = 0xC9;
    private const byte PushCommand = 0x01;
    private const byte DataAccepted = 0x02;
    private const byte Abort = 0x04;
    private const byte StateMask = 0x30;
    private const byte InUseMask = StateMask | 0x07; // state and pending requests; ignores an old error flag
    private const byte StateLastData = 0x20;
    private const byte DataAvailable = 0x80;
    private const byte ControlTarget = 0x04;
    private const byte GetPaletteCommand = 0x51;
    private const int PaletteBytes = 48;
    private const string NotFound = "Command Interface not found. Enable it on the C64U.";
    // One reading at a time: the first to finish would resume the C64 while the other still uses the interface.
    private static readonly SemaphoreSlim UciLock = new(1, 1);
    private const int UciAttempts = 40; // if it is not known whether the interface is switched on
    private static readonly TimeSpan UciSearchTime = TimeSpan.FromSeconds(8);

    /// <summary>Downloads a configured palette file from the C64U's flash disk over FTP.</summary>
    /// <exception cref="IOException">The file could not be downloaded.</exception>
    /// <exception cref="InvalidDataException">The file is not a palette.</exception>
    public static async Task<uint[]> DownloadPaletteAsync(string host, string? password, string fileName,
        CancellationToken token, int port = 21)
    {
        var baseUri = UltimateRestClient.BuildBaseUri(host) ?? throw new IOException("Invalid C64U address.");
        if (fileName.AsSpan().IndexOfAny("/\\\r\n") >= 0 || password?.AsSpan().IndexOfAny('\r', '\n') >= 0)
            throw new IOException("Invalid palette file name or password.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var control = new TcpClient();
            await control.ConnectAsync(baseUri.DnsSafeHost, port, timeout.Token);
            using var reader = new StreamReader(control.GetStream(), Encoding.Latin1);

            await ExpectAsync(reader, '2', timeout.Token);
            await CommandAsync(control, reader, "USER c64uviewer", '3', timeout.Token);
            await CommandAsync(control, reader, "PASS " + password, '2', timeout.Token);
            await CommandAsync(control, reader, "TYPE I", '2', timeout.Token);
            await CommandAsync(control, reader, "CWD " + PaletteDirectory, '2', timeout.Token);
            var passive = PassiveAddress().Match(await CommandAsync(control, reader, "PASV", '2', timeout.Token));
            if (!passive.Success)
                throw new IOException("Unexpected FTP answer to PASV.");

            // Only the port is used; the data connection always goes to the same host.
            int dataPort = int.Parse(passive.Groups[1].Value) << 8 | int.Parse(passive.Groups[2].Value);
            using var data = new TcpClient();
            await data.ConnectAsync(baseUri.DnsSafeHost, dataPort, timeout.Token);
            await CommandAsync(control, reader, "RETR " + fileName, '1', timeout.Token);

            var buffer = new byte[MaxFileSize + 1];
            int length = await data.GetStream().ReadAtLeastAsync(buffer, buffer.Length, false, timeout.Token);
            if (length > MaxFileSize)
                throw new InvalidDataException("The palette file is too large.");

            await ExpectAsync(reader, '2', timeout.Token);
            return VicPalette.ParseVpl(Encoding.Latin1.GetString(buffer, 0, length));
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException or OverflowException ||
                                   ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new IOException("FTP download failed.", ex);
        }
    }

    /// <summary>
    /// Reads the active palette through the Ultimate Command Interface (firmware 3.15+), including changes made
    /// by a running program. The registers are accessed with REST memory reads and writes, which see the memory
    /// configuration of the running program. The C64 is paused for the transaction, so that the program can
    /// neither hide the registers behind RAM (a write would change its memory) nor use the interface meanwhile.
    /// </summary>
    public static async Task<uint[]> ReadActivePaletteAsync(string host, string? password, CancellationToken token)
    {
        await UciLock.WaitAsync(token);
        try
        {
            return await PauseAndReadPaletteAsync(host, password, token);
        }
        finally
        {
            UciLock.Release();
        }
    }

    private static async Task<uint[]> PauseAndReadPaletteAsync(string host, string? password, CancellationToken token)
    {
        bool? enabled = await UltimateRestClient.IsCommandInterfaceEnabledAsync(host, password, token);
        if (enabled == false)
            throw new UltimateRestException(NotFound);

        // The Ultimate stops the C64 preferably while it writes, and a program that draws under the I/O area
        // hides the registers just then. So it can take many attempts to stop it at a suitable moment.
        string problem = "";
        bool present = enabled == true;
        var clock = Stopwatch.StartNew();
        for (int attempt = 0; clock.Elapsed < UciSearchTime && (present || attempt < UciAttempts); attempt++)
        {
            if (attempt > 0)
                await Task.Delay(Random.Shared.Next(3, 25), token); // do not stay in step with the program

            if (!present)
            {
                // Reading these two registers has no side effects.
                problem = await FindUciProblemAsync(host, password, token);
                present = problem != NotFound;
                if (!present)
                    continue;
            }

            try
            {
                await UltimateRestClient.PauseAsync(host, password, token);
                problem = await FindUciProblemAsync(host, password, token);
                if (problem == "")
                    return await ReadPaletteFromUciAsync(host, password, token);
            }
            finally
            {
                await ResumeAsync(host, password);
            }
        }

        throw new UltimateRestException(present && problem == NotFound
            ? "The running program hides the Command Interface. Try again."
            : problem);
    }

    /// <returns>Why the interface cannot be used now, or an empty string.</returns>
    private static async Task<string> FindUciProblemAsync(string host, string? password, CancellationToken token)
    {
        var registers = await UltimateRestClient.ReadMemoryAsync(host, password, UciControl, 2, token);
        if (registers.Length != 2 || registers[1] != UciIdentification)
            return NotFound;
        return (registers[0] & InUseMask) != 0 ? "The Command Interface is in use. Try again later." : "";
    }

    // The C64 must be paused and the interface idle.
    private static async Task<uint[]> ReadPaletteFromUciAsync(string host, string? password, CancellationToken token)
    {
        bool finished = false;
        try
        {
            await UltimateRestClient.WriteMemoryAsync(host, password, UciCommand, ControlTarget, token);
            await UltimateRestClient.WriteMemoryAsync(host, password, UciCommand, GetPaletteCommand, token);
            await UltimateRestClient.WriteMemoryAsync(host, password, UciControl, PushCommand, token);

            // Read status, identification and one response byte at once. A response byte is consumed by
            // reading it, so wait for the reply with the status register alone.
            byte status = 0;
            for (int attempt = 0; attempt < 20 && (status & StateMask) != StateLastData; attempt++)
            {
                if (attempt > 0)
                    await Task.Delay(50, token);
                var answer = await UltimateRestClient.ReadMemoryAsync(host, password, UciControl, 1, token);
                status = answer.Length == 1 ? answer[0] : (byte)0;
            }

            if ((status & StateMask) != StateLastData)
                throw new UltimateRestException("The Command Interface did not answer.");

            var colors = new byte[PaletteBytes];
            for (int i = 0; i < PaletteBytes; i++)
            {
                var response = await UltimateRestClient.ReadMemoryAsync(host, password, UciControl, 3, token);
                if (response.Length != 3 || (response[0] & DataAvailable) == 0)
                    throw new UltimateRestException("This firmware cannot report its palette (3.15 or later needed).");
                colors[i] = response[2];
            }

            await UltimateRestClient.WriteMemoryAsync(host, password, UciControl, DataAccepted, token);
            finished = true;
            return VicPalette.FromRgb(colors);
        }
        finally
        {
            if (!finished)
                await ReleaseAsync(host, password);
        }
    }

    // Must not leave the C64 paused, so it ignores a cancellation and tries again after an error.
    private static async Task ResumeAsync(string host, string? password)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                await UltimateRestClient.ResumeAsync(host, password, CancellationToken.None);
                return;
            }
            catch (UltimateRestException ex)
            {
                Trace.WriteLine(ex);
            }
        }
    }

    // Leaves the interface idle again after a failure, so that programs on the C64 can use it.
    // Also runs after a cancellation, so it does not use the caller's token.
    private static async Task ReleaseAsync(string host, string? password)
    {
        try
        {
            await UltimateRestClient.WriteMemoryAsync(host, password, UciControl, Abort, CancellationToken.None);
        }
        catch (Exception ex) when (ex is UltimateRestException or OperationCanceledException)
        {
            // The original error is more useful.
        }
    }

    private static async Task<string> CommandAsync(TcpClient client, StreamReader reader, string command,
        char expected, CancellationToken token)
    {
        await client.GetStream().WriteAsync(Encoding.Latin1.GetBytes(command + "\r\n"), token);
        return await ExpectAsync(reader, expected, token);
    }

    private static async Task<string> ExpectAsync(StreamReader reader, char expected, CancellationToken token)
    {
        string line = await reader.ReadLineAsync(token) ?? throw new IOException("FTP connection closed.");
        if (line.Length > 3 && line[3] == '-') // multi-line answer ends with "code "
        {
            string end = line[..3] + " ";
            while (!line.StartsWith(end, StringComparison.Ordinal))
                line = await reader.ReadLineAsync(token) ?? throw new IOException("FTP connection closed.");
        }

        return line.StartsWith(expected) ? line : throw new IOException($"FTP error: {line}");
    }

    [GeneratedRegex(@"\(\d+,\d+,\d+,\d+,(\d+),(\d+)\)")]
    private static partial Regex PassiveAddress();
}
