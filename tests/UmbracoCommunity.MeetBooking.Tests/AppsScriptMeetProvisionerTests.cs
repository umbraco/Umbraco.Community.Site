using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.MeetBooking.Google;
using UmbracoCommunity.MeetBooking.Models;
using Xunit;

namespace UmbracoCommunity.MeetBooking.Tests;

public class AppsScriptMeetProvisionerTests
{
    private static readonly string OkBody = """
        {"ok":true,"state":{"eventId":"evt1","htmlLink":"https://calendar.google.com/x","meetingCode":"abc-defg-hij",
        "meetUri":"https://meet.google.com/abc-defg-hij","spaceName":"spaces/XYZ","configured":true,"cohostManual":true,
        "cohostInstructions":"Open the event → gear → Co-hosts"}}
        """;

    private static readonly string FailedBody = """
        {"ok":false,"step":"cohost","error":"POST v2beta/spaces/XYZ/members → HTTP 403: preview","state":{"eventId":"evt1",
        "meetingCode":"abc-defg-hij","meetUri":"https://meet.google.com/abc-defg-hij","spaceName":"spaces/XYZ","configured":true}}
        """;

    private static (AppsScriptMeetProvisioner sut, StubHandler handler) Create(HttpStatusCode status, string body, bool configured = true)
    {
        var handler = new StubHandler(status, body);
        var client = new AppsScriptHttpClient(new HttpClient(handler));
        var options = TestHelpers.Options(o =>
        {
            if (!configured) return;
            o.AppsScript.WebAppUrl = "https://script.google.com/macros/s/ID/exec";
            o.AppsScript.SharedSecret = "s3cret";
        });
        return (new AppsScriptMeetProvisioner(client, options, NullLogger<AppsScriptMeetProvisioner>.Instance), handler);
    }

    [Fact]
    public async Task Success_body_yields_ok_with_full_state()
    {
        var (sut, _) = Create(HttpStatusCode.OK, OkBody);

        var result = await sut.ProvisionAsync(TestHelpers.Request(), null, CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal("https://meet.google.com/abc-defg-hij", result.State.MeetUri);
        Assert.Equal("spaces/XYZ", result.State.SpaceName);
        Assert.True(result.State.CohostManual);
        Assert.True(result.State.IsComplete);
    }

    [Fact]
    public async Task Failure_body_yields_step_error_and_partial_state()
    {
        var (sut, _) = Create(HttpStatusCode.OK, FailedBody);

        var result = await sut.ProvisionAsync(TestHelpers.Request(), null, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("cohost", result.Step);
        Assert.Contains("403", result.Error);
        Assert.Equal("evt1", result.State.EventId);
        Assert.True(result.State.Configured);
        Assert.False(result.State.IsComplete);
    }

    [Fact]
    public async Task Request_body_carries_the_contract_fields_and_previous_state()
    {
        var (sut, handler) = Create(HttpStatusCode.OK, OkBody);
        var previous = new MeetProvisioningState { EventId = "evt1", MeetingCode = "abc-defg-hij" };

        await sut.ProvisionAsync(TestHelpers.Request(), previous, CancellationToken.None);

        var sent = JsonDocument.Parse(handler.LastBody!).RootElement;
        Assert.Equal("s3cret", sent.GetProperty("token").GetString());
        Assert.Equal(TestHelpers.RecordId.ToString("N"), sent.GetProperty("recordId").GetString());
        Assert.Equal("Umbraco London meetup", sent.GetProperty("title").GetString());
        Assert.Equal("jane@gmail.com", sent.GetProperty("cohostEmail").GetString());
        Assert.Equal("2026-09-17T19:00:00", sent.GetProperty("startLocal").GetString());
        Assert.Equal(90, sent.GetProperty("durationMinutes").GetInt32());
        Assert.Equal("Europe/London", sent.GetProperty("timeZone").GetString());
        Assert.True(sent.GetProperty("recordMeeting").GetBoolean());
        Assert.Equal("Monthly meetup.", sent.GetProperty("description").GetString());
        Assert.Equal("evt1", sent.GetProperty("state").GetProperty("eventId").GetString());
        Assert.False(sent.GetProperty("state").TryGetProperty("spaceName", out _), "nulls are omitted");
        Assert.Equal("https://script.google.com/macros/s/ID/exec", handler.LastRequest!.RequestUri!.ToString());
    }

    [Fact]
    public async Task No_previous_state_omits_the_state_property()
    {
        var (sut, handler) = Create(HttpStatusCode.OK, OkBody);
        await sut.ProvisionAsync(TestHelpers.Request(), null, CancellationToken.None);
        Assert.False(JsonDocument.Parse(handler.LastBody!).RootElement.TryGetProperty("state", out _));
    }

    [Fact]
    public async Task Ok_with_incomplete_state_is_a_contract_failure_not_a_success()
    {
        var (sut, _) = Create(HttpStatusCode.OK, "{\"ok\":true}");

        var result = await sut.ProvisionAsync(TestHelpers.Request(), null, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("contract", result.Step);
    }

    [Theory]
    [InlineData("http://script.google.com/macros/s/ID/exec")]
    [InlineData("not a url")]
    public async Task Non_https_or_malformed_url_fails_without_sending(string url)
    {
        var handler = new StubHandler(HttpStatusCode.OK, OkBody);
        var sut = new AppsScriptMeetProvisioner(new AppsScriptHttpClient(new HttpClient(handler)),
            TestHelpers.Options(o => { o.AppsScript.WebAppUrl = url; o.AppsScript.SharedSecret = "s"; }),
            NullLogger<AppsScriptMeetProvisioner>.Instance);

        var result = await sut.ProvisionAsync(TestHelpers.Request(), null, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("https", result.Error);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task Html_response_is_a_transport_failure_that_keeps_previous_state()
    {
        var (sut, _) = Create(HttpStatusCode.OK, "<!doctype html><html><body>Sign in – Google Accounts</body></html>");
        var previous = new MeetProvisioningState { EventId = "evt1" };

        var result = await sut.ProvisionAsync(TestHelpers.Request(), previous, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(AppsScriptMeetProvisioner.TransportStep, result.Step);
        Assert.Contains("non-JSON", result.Error);
        Assert.Contains("Sign in", result.Error);
        Assert.Equal("evt1", result.State.EventId);
    }

    [Fact]
    public async Task Network_error_is_a_transport_failure()
    {
        var handler = new StubHandler(new HttpRequestException("boom"));
        var sut = new AppsScriptMeetProvisioner(new AppsScriptHttpClient(new HttpClient(handler)),
            TestHelpers.Options(o => { o.AppsScript.WebAppUrl = "https://x/exec"; o.AppsScript.SharedSecret = "s"; }),
            NullLogger<AppsScriptMeetProvisioner>.Instance);

        var result = await sut.ProvisionAsync(TestHelpers.Request(), null, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(AppsScriptMeetProvisioner.TransportStep, result.Step);
        Assert.Equal("boom", result.Error);
    }

    [Fact]
    public async Task Missing_configuration_fails_without_calling_anything()
    {
        var (sut, handler) = Create(HttpStatusCode.OK, OkBody, configured: false);

        var result = await sut.ProvisionAsync(TestHelpers.Request(), null, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("not configured", result.Error);
        Assert.Null(handler.LastRequest);
    }

    internal sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;
        private readonly Exception? _throw;

        public StubHandler(HttpStatusCode status, string body) { _status = status; _body = body; }
        public StubHandler(Exception toThrow) { _throw = toThrow; _body = ""; }

        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (_throw is not null) throw _throw;
            return new HttpResponseMessage(_status) { Content = new StringContent(_body) };
        }
    }
}
