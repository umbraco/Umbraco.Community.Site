using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using UmbracoCommunity.Web.Features.WebBotAuth;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.WebBotAuth;

/// <summary>Our outgoing requests are signed the way Cloudflare's Web Bot Auth verifies them, like the crawler's.</summary>
public class WebBotAuthRequestSigningTests
{
    private const string Directory = "https://community.example/.well-known/http-message-signatures-directory";
    private const long Now = 1_800_000_000;

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Now);
    }

    private static (KeyDirectoryService Service, Ed25519PublicKeyParameters Public) Create(bool withKey = true)
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = gen.GenerateKeyPair();
        var pem = new StringWriter();
        new PemWriter(pem).WriteObject(pair.Private);

        var options = Options.Create(new WebBotAuthOptions { SigningPrivateKey = withKey ? pem.ToString() : null, KeyDirectoryUrl = Directory });
        return (new KeyDirectoryService(options, new FixedTime(), NullLogger<KeyDirectoryService>.Instance), (Ed25519PublicKeyParameters)pair.Public);
    }

    private static bool Verifies(Ed25519PublicKeyParameters key, string signatureBase, string signature)
    {
        var verifier = new Ed25519Signer();
        verifier.Init(false, key);
        var data = Encoding.UTF8.GetBytes(signatureBase);
        verifier.BlockUpdate(data, 0, data.Length);
        return verifier.VerifySignature(Convert.FromBase64String(Regex.Match(signature, "^sig1=:(.+):$").Groups[1].Value));
    }

    [Fact]
    public void A_request_is_signed_over_its_authority_and_signature_agent_with_the_web_bot_auth_tag()
    {
        var (service, key) = Create();

        var signed = service.SignRequest(new Uri("https://Medium.com/@someone/a-post"));

        signed.SignatureAgent.Should().Be($"\"{Directory}\"");
        var parameters = signed.SignatureInput["sig1=".Length..];
        parameters.Should().StartWith("(\"@authority\" \"signature-agent\");")
            .And.Contain($"created={Now};")
            .And.Contain($"expires={Now + 60};")
            .And.Contain("alg=\"ed25519\"")
            .And.MatchRegex("nonce=\"[A-Za-z0-9+/=]{44}\"")
            .And.EndWith("tag=\"web-bot-auth\"");

        var signatureBase = $"\"@authority\": medium.com\n\"signature-agent\": \"{Directory}\"\n\"@signature-params\": {parameters}";
        Verifies(key, signatureBase, signed.Signature).Should().BeTrue();
    }

    [Fact]
    public void A_port_that_is_not_the_default_is_part_of_the_authority()
    {
        var (service, key) = Create();

        var signed = service.SignRequest(new Uri("https://example.org:8443/x"));

        var parameters = signed.SignatureInput["sig1=".Length..];
        Verifies(key, $"\"@authority\": example.org:8443\n\"signature-agent\": \"{Directory}\"\n\"@signature-params\": {parameters}", signed.Signature)
            .Should().BeTrue();
    }

    [Fact]
    public void Every_signature_gets_its_own_nonce()
    {
        var (service, _) = Create();
        var uri = new Uri("https://example.org/");

        service.SignRequest(uri).SignatureInput.Should().NotBe(service.SignRequest(uri).SignatureInput);
    }

    [Fact]
    public async Task The_handler_adds_the_three_headers_to_each_request()
    {
        var (service, _) = Create();
        var seen = new List<HttpRequestMessage>();
        using var client = new HttpClient(new WebBotAuthSigningHandler(service, NullLogger<WebBotAuthSigningHandler>.Instance)
        {
            InnerHandler = new Capture(seen),
        });

        await client.GetAsync("https://example.org/one");
        await client.GetAsync("https://other.example/two");

        seen.Should().HaveCount(2).And.OnlyContain(r =>
            r.Headers.Contains("Signature-Agent") && r.Headers.Contains("Signature-Input") && r.Headers.Contains("Signature"));
    }

    [Fact]
    public async Task Without_a_key_requests_go_out_unsigned()
    {
        var (service, _) = Create(withKey: false);
        var seen = new List<HttpRequestMessage>();
        using var client = new HttpClient(new WebBotAuthSigningHandler(service, NullLogger<WebBotAuthSigningHandler>.Instance)
        {
            InnerHandler = new Capture(seen),
        });

        await client.GetAsync("https://example.org/");

        seen.Single().Headers.Contains("Signature").Should().BeFalse();
    }

    private sealed class Capture(List<HttpRequestMessage> seen) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            seen.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
