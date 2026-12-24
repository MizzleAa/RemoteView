using System.Security.Cryptography;
using System.Text;
using RemoteView.Core.Model;
using RemoteView.Infrastructure.Security;

namespace RemoteView.Infrastructure.Tests;

public sealed class DpapiCredentialProtectorTests
{
    private readonly DpapiCredentialProtector _protector = new();

    [Theory]
    [InlineData(DummySecrets.Password)]
    [InlineData("")]
    [InlineData("더미-암호-한글 ✓ 😀")]
    [InlineData("  spaces and \"quotes\" \\ and \n newline  ")]
    public void ProtectThenUnprotect_ReturnsOriginal(string plain)
    {
        var secret = _protector.Protect(plain);

        Assert.Equal(plain, _protector.Unprotect(secret));
    }

    [Fact]
    public void Protect_UsesDpapiSchemeAndHidesPlaintext()
    {
        var secret = _protector.Protect(DummySecrets.Password);

        Assert.Equal("dpapi-user-v1", secret.Scheme);
        Assert.Equal(DpapiCredentialProtector.Scheme, secret.Scheme);
        foreach (var form in DummySecrets.Forms(DummySecrets.Password))
        {
            Assert.DoesNotContain(form, secret.Data, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(DummySecrets.Password, secret.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(secret.Data, secret.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Protect_SamePlaintextTwice_ProducesDifferentData()
    {
        var first = _protector.Protect(DummySecrets.Password);
        var second = _protector.Protect(DummySecrets.Password);

        Assert.NotEqual(first.Data, second.Data);
    }

    [Fact]
    public void Unprotect_UnknownScheme_ThrowsCryptographicException()
    {
        var secret = _protector.Protect(DummySecrets.Password) with { Scheme = "plain" };

        Assert.Throws<CryptographicException>(() => _protector.Unprotect(secret));
    }

    [Fact]
    public void Unprotect_TamperedData_ThrowsCryptographicException()
    {
        var secret = _protector.Protect(DummySecrets.Password);
        var bytes = Convert.FromBase64String(secret.Data);
        bytes[^5] ^= 0xFF;

        Assert.ThrowsAny<CryptographicException>(() => _protector.Unprotect(secret with { Data = Convert.ToBase64String(bytes) }));
    }

    [Theory]
    [InlineData("not base64 !!")]
    [InlineData("")]
    public void Unprotect_InvalidData_ThrowsCryptographicException(string data)
    {
        Assert.ThrowsAny<CryptographicException>(() => _protector.Unprotect(new ProtectedSecret(DpapiCredentialProtector.Scheme, data)));
    }

    [Fact]
    public void Unprotect_DataProtectedWithoutAppEntropy_Fails()
    {
        var foreign = ProtectedData.Protect(Encoding.UTF8.GetBytes(DummySecrets.Password), optionalEntropy: null, DataProtectionScope.CurrentUser);
        var secret = new ProtectedSecret(DpapiCredentialProtector.Scheme, Convert.ToBase64String(foreign));

        Assert.ThrowsAny<CryptographicException>(() => _protector.Unprotect(secret));
    }

    [Fact]
    public void ExceptionMessages_DoNotContainPlaintextOrData()
    {
        var secret = _protector.Protect(DummySecrets.Password) with { Scheme = "unknown" };

        var ex = Assert.Throws<CryptographicException>(() => _protector.Unprotect(secret));

        Assert.DoesNotContain(DummySecrets.Password, ex.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(secret.Data, ex.ToString(), StringComparison.Ordinal);
    }
}
