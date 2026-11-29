using System;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DS5Dongle.RuntimeSetup
{
    internal static class MicrosoftInstaller
    {
        private const long MaximumInstallerBytes = 300L * 1024 * 1024;

        internal static async Task<HttpResponseMessage> Get(HttpClient client, Uri uri, HttpCompletionOption completion, CancellationToken cancellation)
        {
            CheckMicrosoftUrl(uri);
            var response = await client.GetAsync(uri, completion, cancellation);
            try
            {
                response.EnsureSuccessStatusCode();
                CheckMicrosoftUrl(response.RequestMessage.RequestUri);
                return response;
            }
            catch { response.Dispose(); throw; }
        }

        private static void CheckMicrosoftUrl(Uri uri)
        {
            bool microsoft = uri.Host.Equals("aka.ms", StringComparison.OrdinalIgnoreCase) ||
                uri.Host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase) ||
                uri.Host.Equals("dotnetcli.blob.core.windows.net", StringComparison.OrdinalIgnoreCase);
            if (!microsoft || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo))
                throw new InvalidDataException(Program.Local("下载地址不是微软的 HTTPS 地址。", "The download is not from a Microsoft HTTPS address."));
        }

        internal static async Task Download(HttpClient client, Uri uri, string destination, CancellationToken cancellation)
        {
            using (var response = await Get(client, uri, HttpCompletionOption.ResponseHeadersRead, cancellation))
            using (var input = await response.Content.ReadAsStreamAsync())
            using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                long read = 0;
                byte[] buffer = new byte[65536];
                int bytes;
                while ((bytes = await input.ReadAsync(buffer, 0, buffer.Length, cancellation)) != 0)
                {
                    read += bytes;
                    if (read > MaximumInstallerBytes)
                        throw new InvalidDataException(Program.Local("安装程序超出预期大小。", "The installer exceeds the expected size."));
                    await output.WriteAsync(buffer, 0, bytes, cancellation);
                }
            }
        }

        internal static void Verify(string path, string sha512)
        {
            if (sha512 != null)
            {
                using (var stream = File.OpenRead(path))
                using (var hash = SHA512.Create())
                {
                    string actual = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
                    if (!actual.Equals(sha512, StringComparison.OrdinalIgnoreCase))
                        throw new CryptographicException(Program.Local("下载文件与微软公布的校验值不符。", "The file does not match Microsoft's checksum."));
                }
            }
            if (!HasTrustedMicrosoftSignature(path))
                throw new CryptographicException(Program.Local("无法验证安装程序的微软数字签名。", "The installer's Microsoft signature could not be verified."));
        }

        internal static bool HasTrustedMicrosoftSignature(string path)
        {
            Guid policy = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            IntPtr filePath = Marshal.StringToHGlobalUni(path);
            IntPtr fileInfo = IntPtr.Zero;
            try
            {
                int fileInfoSize = Marshal.SizeOf(typeof(TrustFile));
                fileInfo = Marshal.AllocHGlobal(fileInfoSize);
                Marshal.StructureToPtr(new TrustFile { Size = (uint)fileInfoSize, Path = filePath }, fileInfo, false);
                var data = new TrustData
                {
                    Size = (uint)Marshal.SizeOf(typeof(TrustData)),
                    UIChoice = 2, // WTD_UI_NONE
                    UnionChoice = 1, // WTD_CHOICE_FILE
                    File = fileInfo
                };
                if (WinVerifyTrust(new IntPtr(-1), ref policy, ref data) != 0)
                    return false;
                using (var signed = X509Certificate.CreateFromSignedFile(path))
                using (var certificate = new X509Certificate2(signed))
                    return IsMicrosoftPublisher(certificate);
            }
            finally
            {
                Marshal.FreeHGlobal(fileInfo);
                Marshal.FreeHGlobal(filePath);
            }
        }

        private static bool IsMicrosoftPublisher(X509Certificate2 certificate)
        {
            const uint AttributeName = 3; // CERT_NAME_ATTR_TYPE
            IntPtr organizationOid = Marshal.StringToHGlobalAnsi("2.5.4.10");
            try
            {
                var name = new StringBuilder(128);
                return CertGetNameStringW(certificate.Handle, AttributeName, 0, organizationOid, name, (uint)name.Capacity) > 1 &&
                    name.ToString().Equals("Microsoft Corporation", StringComparison.OrdinalIgnoreCase);
            }
            finally { Marshal.FreeHGlobal(organizationOid); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustFile
        {
            internal uint Size;
            internal IntPtr Path, Handle, Subject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            internal uint Size;
            internal IntPtr PolicyData, SipData;
            internal uint UIChoice, RevocationChecks, UnionChoice;
            internal IntPtr File;
            internal uint StateAction;
            internal IntPtr StateData, UrlReference;
            internal uint ProviderFlags, UIContext;
            internal IntPtr SignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CertGetNameStringW(IntPtr certificate, uint nameType, uint flags, IntPtr typeParameter,
            StringBuilder name, uint characterCount);
    }
}
