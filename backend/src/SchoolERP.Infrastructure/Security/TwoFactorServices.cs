using Microsoft.AspNetCore.DataProtection;
using QRCoder;
using SchoolERP.Application.Common;

namespace SchoolERP.Infrastructure.Security;

public sealed class DataProtectionTwoFactorProtector(IDataProtectionProvider provider) : ITwoFactorSecretProtector
{
    private readonly IDataProtector _p = provider.CreateProtector("SchoolERP.TwoFactorSecrets.v1");
    public string Protect(string plain) => _p.Protect(plain);
    public string Unprotect(string cipher) => _p.Unprotect(cipher);
}

/// <summary>Draws the authenticator-app QR code on the server, so no third-party QR service ever sees the secret.</summary>
public sealed class QrCoderRenderer : IQrCodeRenderer
{
    public string Svg(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(data).GetGraphic(8, "#000000", "#ffffff", true, SvgQRCode.SizingMode.ViewBoxAttribute);
    }
}
