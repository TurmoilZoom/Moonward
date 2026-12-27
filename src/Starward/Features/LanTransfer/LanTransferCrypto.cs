using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 传输用的证书与身份证明。
/// </summary>
/// <remarks>
/// 局域网里没有可信的证书颁发机构，用自签证书加密，再靠验证码证明身份：
/// 两端都由「验证码 + 盐 + 证书指纹」派生密钥，互相证明自己算得出来，验证码本身不上网络。
/// 指纹参与派生，中间人换上自己的证书后，两端算出的密钥就对不上。
/// 验证码只有 6 位，能实时劫持连接的攻击者仍可以离线穷举，所以共享时才监听、错误次数有上限、每次共享换新的验证码。
/// 发送端没有要求输入验证码时（默认）会直接把它交给对方，此时只有加密，不证明身份：同一网络里的人都能连接。
/// </remarks>
internal static class LanTransferCrypto
{

    /// <summary>
    /// 生成一张只在本次共享期间有效的自签证书，用完要交给 <see cref="DeleteCertificate"/>。
    /// </summary>
    /// <remarks>
    /// Windows 的 Schannel 用不了只在内存里的私钥（握手时报 0x8009030E No credentials are available），
    /// 所以导出 PFX 再以持久化密钥重新加载。
    /// </remarks>
    /// <exception cref="CryptographicException">生成或加载证书失败。</exception>
    public static X509Certificate2 CreateCertificate()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={LanTransferProtocol.CertificateHostName}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        // serverAuth
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        // 有效期不起作用（接收端不检查），留宽一些，免得系统因两台电脑时钟不一致而拒绝
        using X509Certificate2 ephemeral = request.CreateSelfSigned(now.AddDays(-2), now.AddDays(30));
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        byte[] pfx = ephemeral.Export(X509ContentType.Pfx, password);
        try
        {
            return X509CertificateLoader.LoadPkcs12(pfx, password, X509KeyStorageFlags.UserKeySet);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
        }
    }


    /// <summary>
    /// 释放证书并删掉它的密钥容器，否则每次共享都会在用户的密钥文件夹里留下一份。
    /// </summary>
    public static void DeleteCertificate(X509Certificate2 certificate)
    {
        try
        {
            using ECDsa? key = certificate.GetECDsaPrivateKey();
            if (key is ECDsaCng cng)
            {
                cng.Key.Delete();
            }
        }
        // 删不掉只是留下一份没有用处的密钥，不影响功能
        catch (CryptographicException) { }
        catch (PlatformNotSupportedException) { }
        certificate.Dispose();
    }


    /// <summary>
    /// 由验证码派生密钥，约需几十毫秒，不要在界面线程调用。
    /// </summary>
    /// <param name="code">验证码。</param>
    /// <param name="salt">发送端本次共享的盐。</param>
    /// <param name="certificateHash">发送端证书的 SHA-256 指纹：发送端用自己的，接收端用 TLS 握手时看到的。</param>
    public static byte[] DeriveKey(string code, byte[] salt, byte[] certificateHash)
    {
        byte[] fullSalt = [.. salt, .. certificateHash];
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(code), fullSalt, LanTransferProtocol.KeyIterations, HashAlgorithmName.SHA256, LanTransferProtocol.NonceLength);
    }


    /// <summary>
    /// 计算一次连接的身份证明。
    /// </summary>
    /// <param name="key"><see cref="DeriveKey"/> 的结果。</param>
    /// <param name="isServer">发送端还是接收端的证明，两者不同，不能把对方的证明原样送回去。</param>
    /// <param name="serverNonce">发送端在这条连接上给出的随机数。</param>
    /// <param name="clientNonce">接收端在这条连接上给出的随机数。</param>
    public static byte[] CreateProof(byte[] key, bool isServer, byte[] serverNonce, byte[] clientNonce)
    {
        byte[] data = [isServer ? (byte)1 : (byte)0, .. serverNonce, .. clientNonce];
        return HMACSHA256.HashData(key, data);
    }


    /// <summary>
    /// 以固定时间比较身份证明。
    /// </summary>
    public static bool IsProofValid(byte[]? proof, byte[] expected)
    {
        return proof is not null && CryptographicOperations.FixedTimeEquals(proof, expected);
    }

}
