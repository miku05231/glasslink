using System;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace GlassLink.Core.Net;

public enum PacketType : byte
{
    Video = 1,
    Control = 2,
    Audio = 3
}

[Flags]
public enum PacketFlags : byte
{
    None = 0,
    KeyFrame = 1
}

public readonly record struct PacketHeader(
    PacketType Type,
    PacketFlags Flags,
    int Length,
    long PtsUs,
    int Width,
    int Height,
    int Fps,
    int Rotation)
{
    public const int Size = 36;
    public static readonly byte[] Magic = { (byte)'G', (byte)'L', (byte)'S', (byte)'1' };

    public void Write(Span<byte> buffer)
    {
        if (buffer.Length < Size)
        {
            throw new ArgumentException("buffer too small", nameof(buffer));
        }

        Magic.CopyTo(buffer);
        buffer[4] = (byte)Type;
        buffer[5] = (byte)Flags;
        buffer[6] = 0;
        buffer[7] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(buffer[8..], Length);
        BinaryPrimitives.WriteInt64LittleEndian(buffer[12..], PtsUs);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[20..], Width);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[24..], Height);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer[28..], (ushort)Fps);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer[30..], (ushort)Rotation);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[32..], 0);
    }

    public static bool TryRead(ReadOnlySpan<byte> buffer, out PacketHeader header)
    {
        header = default;
        if (buffer.Length < Size ||
            buffer[0] != Magic[0] || buffer[1] != Magic[1] || buffer[2] != Magic[2] || buffer[3] != Magic[3])
        {
            return false;
        }

        header = new PacketHeader(
            (PacketType)buffer[4],
            (PacketFlags)buffer[5],
            BinaryPrimitives.ReadInt32LittleEndian(buffer[8..]),
            BinaryPrimitives.ReadInt64LittleEndian(buffer[12..]),
            BinaryPrimitives.ReadInt32LittleEndian(buffer[20..]),
            BinaryPrimitives.ReadInt32LittleEndian(buffer[24..]),
            BinaryPrimitives.ReadUInt16LittleEndian(buffer[28..]),
            BinaryPrimitives.ReadUInt16LittleEndian(buffer[30..]));
        return header.Length >= 0 && header.Length <= 32 * 1024 * 1024;
    }
}

public static class ControlJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static byte[] Serialize(object message) => JsonSerializer.SerializeToUtf8Bytes(message, Options);
}

public static class DeviceTypes
{
    public const string Pc = "pc";
    public const string Phone = "phone";

    public static string Normalize(string? value)
        => string.Equals(value, Phone, StringComparison.OrdinalIgnoreCase) ? Phone : Pc;
}

public static class ControlTypes
{
    public const string Hello = "hello";
    public const string Welcome = "welcome";
    public const string Denied = "denied";
    public const string Display = "display";
    public const string Displays = "displays";
    public const string SelectDisplay = "selectDisplay";
    public const string Input = "input";
    public const string Stats = "stats";
    public const string KeyFrame = "keyframe";
    public const string Ping = "ping";
    public const string Pong = "pong";
    public const string Bye = "bye";
}

public sealed record HelloMessage(
    string Type = ControlTypes.Hello,
    string Name = "Android",
    string DeviceId = "",
    string DeviceType = DeviceTypes.Pc,
    int Version = 1);

public sealed record WelcomeMessage(
    string Type = ControlTypes.Welcome,
    string Name = "Windows",
    string DeviceId = "",
    string DeviceType = DeviceTypes.Pc,
    string? Error = null,
    int Version = 1);

public sealed record DisplayMessage(
    string Type = ControlTypes.Display,
    int Width = 0,
    int Height = 0,
    int Fps = 60,
    int Rotation = 0,
    bool Interactive = true,
    int DisplayIndex = 0,
    string? DisplayName = null);

public sealed record DisplayEntryDto(
    int Index = 0,
    string Name = "",
    string DeviceName = "",
    int Width = 0,
    int Height = 0,
    bool Primary = false,
    bool Virtual = false,
    bool Active = false);

public sealed record DisplaysMessage(
    string Type = ControlTypes.Displays,
    DisplayEntryDto[]? Displays = null);

public sealed record SelectDisplayMessage(
    string Type = ControlTypes.SelectDisplay,
    int Index = 0);

public sealed record InputMessage(
    string Type = ControlTypes.Input,
    string Kind = "move",
    double X = 0,
    double Y = 0,
    int Button = 0,
    int Delta = 0,
    int Vk = 0,
    string? Text = null);

public sealed record StatsMessage(
    string Type = ControlTypes.Stats,
    double Fps = 0,
    double DecodeMs = 0,
    int Queue = 0,
    long RttMs = 0);

public sealed record KeyFrameMessage(string Type = ControlTypes.KeyFrame);

public sealed record ByeMessage(string Type = ControlTypes.Bye, string Reason = "");
