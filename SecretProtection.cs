using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrispShot;

/// <summary>
/// Encrypts credential strings when they are written to settings.json and decrypts
/// them when the settings are loaded. Uses Windows DPAPI (current user), so the
/// file cannot be moved to another Windows account and still reveal the secrets.
/// </summary>
public sealed class ProtectedStringConverter : JsonConverter<string>
{
    private const string Prefix = "dpapi:";

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string? value = reader.GetString();
        if (string.IsNullOrEmpty(value)) return "";
        if (!value.StartsWith(Prefix, StringComparison.Ordinal)) return value; // legacy plaintext
        try
        {
            return SecretProtection.Unprotect(value[Prefix.Length..]);
        }
        catch
        {
            // Wrong user/machine or corrupted value: behave like an unset credential.
            return "";
        }
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (string.IsNullOrEmpty(value))
        {
            writer.WriteStringValue("");
            return;
        }

        writer.WriteStringValue(Prefix + SecretProtection.Protect(value));
    }
}

internal static class SecretProtection
{
    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static string Protect(string plaintext) =>
        Convert.ToBase64String(Transform(Encoding.UTF8.GetBytes(plaintext), protect: true));

    public static string Unprotect(string base64) =>
        Encoding.UTF8.GetString(Transform(Convert.FromBase64String(base64), protect: false));

    private static byte[] Transform(byte[] data, bool protect)
    {
        IntPtr inputPtr = Marshal.AllocHGlobal(data.Length);
        try
        {
            Marshal.Copy(data, 0, inputPtr, data.Length);
            var input = new DataBlob { cbData = data.Length, pbData = inputPtr };
            var output = new DataBlob();

            bool ok = protect
                ? CryptProtectData(ref input, "CrispShot", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out output);

            if (!ok)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            try
            {
                byte[] result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            finally
            {
                if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(inputPtr);
        }
    }
}
