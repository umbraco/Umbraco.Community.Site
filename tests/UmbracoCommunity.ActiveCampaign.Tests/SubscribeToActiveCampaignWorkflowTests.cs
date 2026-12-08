using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Moq;
using Umbraco.Forms.Core;
using Umbraco.Forms.Core.Enums;
using Umbraco.Forms.Core.Models;
using UmbracoCommunity.ActiveCampaign.Workflows;
using Xunit;
using Record = Umbraco.Forms.Core.Persistence.Dtos.Record;

namespace UmbracoCommunity.ActiveCampaign.Tests;

public class SubscribeToActiveCampaignWorkflowTests
{
    private const string SyncOk = """{"contact":{"email":"jane@example.com","id":"113","cdate":"2026-09-28T10:00:00-05:00"},"fieldValues":[]}""";
    private const string ListOk = """{"contactList":{"contact":"113","list":"7","status":1,"id":"42"}}""";
    private const string TagOk = """{"contactTag":{"contact":"113","tag":"12","id":"9"}}""";

    private readonly TestHelpers.ScriptedHandler _handler = new();
    private readonly TestHelpers.CapturingLogger<SubscribeToActiveCampaignWorkflow> _logger = new();
    private readonly Form _form = TestHelpers.Form("email", "firstName", "lastName", "newsletterConsent");

    private SubscribeToActiveCampaignWorkflow Create(
        string? baseUrl = TestHelpers.BaseUrl,
        string? apiKey = TestHelpers.ApiKey,
        Action<SubscribeToActiveCampaignWorkflow>? configure = null)
    {
        // Strict: the workflow must ask for its own named client, nothing else.
        var factory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        factory.Setup(f => f.CreateClient(SubscribeToActiveCampaignWorkflow.HttpClientName))
            .Returns(() => new HttpClient(_handler, disposeHandler: false));

        var sut = new SubscribeToActiveCampaignWorkflow(factory.Object, TestHelpers.Options(baseUrl, apiKey), _logger)
        {
            ListId = "7",
            EmailFieldAlias = "email",
            FirstNameFieldAlias = "firstName",
            LastNameFieldAlias = "lastName",
            ConsentFieldAlias = "newsletterConsent",
        };
        configure?.Invoke(sut);
        return sut;
    }

    private WorkflowExecutionContext Context(Record record) => new(record, _form, FormState.Submitted);

    private Record ValidRecord(Action<Dictionary<string, object?>>? tweak = null)
    {
        var values = new Dictionary<string, object?>
        {
            ["email"] = "jane@example.com",
            ["firstName"] = "Jane",
            ["lastName"] = "Doe",
            ["newsletterConsent"] = true,
        };
        tweak?.Invoke(values);
        return TestHelpers.Record(_form, values);
    }

    [Fact]
    public void Identity_is_stable()
    {
        var sut = Create();

        Assert.Equal(new Guid("e93cf240-8336-4561-aab0-6b6ceda07775"), sut.Id); // a changed id orphans every form the workflow is attached to
        Assert.Equal("Subscribe to ActiveCampaign", sut.Name);
    }

    [Fact]
    public async Task Success_syncs_the_contact_then_subscribes_it_to_the_list()
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.Created, ListOk);

        var status = await Create().ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
        Assert.Equal(2, _handler.Requests.Count);

        var sync = _handler.Requests[0];
        Assert.Equal(HttpMethod.Post, sync.Method);
        Assert.Equal(new Uri("https://example.api-us1.com/api/3/contact/sync"), sync.Uri);
        Assert.Equal(TestHelpers.ApiKey, sync.ApiToken);
        Assert.Equal("application/json", sync.ContentType);
        var contact = JsonDocument.Parse(sync.Body!).RootElement.GetProperty("contact");
        Assert.Equal("jane@example.com", contact.GetProperty("email").GetString());
        Assert.Equal("Jane", contact.GetProperty("firstName").GetString());
        Assert.Equal("Doe", contact.GetProperty("lastName").GetString());

        var list = _handler.Requests[1];
        Assert.Equal(HttpMethod.Post, list.Method);
        Assert.Equal(new Uri("https://example.api-us1.com/api/3/contactLists"), list.Uri);
        Assert.Equal(TestHelpers.ApiKey, list.ApiToken);
        var contactList = JsonDocument.Parse(list.Body!).RootElement.GetProperty("contactList");
        Assert.Equal(7, contactList.GetProperty("list").GetInt64());
        Assert.Equal(113, contactList.GetProperty("contact").GetInt64()); // the id comes from the contact/sync response
        Assert.Equal(1, contactList.GetProperty("status").GetInt32());
    }

    [Theory]
    [InlineData("https://example.api-us1.com/api/3")]
    [InlineData("https://example.api-us1.com/api/3/")]
    [InlineData("  https://example.api-us1.com/api/3//  ")]
    public async Task Base_url_with_or_without_a_trailing_slash_keeps_the_api_3_segment(string baseUrl)
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk);

        await Create(baseUrl: baseUrl).ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(
            new[]
            {
                "https://example.api-us1.com/api/3/contact/sync",
                "https://example.api-us1.com/api/3/contactLists",
            },
            _handler.Requests.Select(r => r.Uri.ToString()));
    }

    [Fact]
    public async Task Names_are_omitted_rather_than_blanked_when_not_mapped_or_empty()
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk);
        var sut = Create(configure: w => w.LastNameFieldAlias = "");

        await sut.ExecuteAsync(Context(ValidRecord(v => v["firstName"] = "  ")));

        var contact = JsonDocument.Parse(_handler.Requests[0].Body!).RootElement.GetProperty("contact");
        Assert.False(contact.TryGetProperty("firstName", out _));
        Assert.False(contact.TryGetProperty("lastName", out _));
    }

    [Fact]
    public async Task A_contact_id_sent_as_a_json_number_is_accepted_too()
    {
        _handler.Respond(HttpStatusCode.OK, """{"contact":{"id":113}}""").Respond(HttpStatusCode.OK, ListOk);

        var status = await Create().ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
        Assert.Equal(113, JsonDocument.Parse(_handler.Requests[1].Body!).RootElement
            .GetProperty("contactList").GetProperty("contact").GetInt64());
    }

    [Fact]
    public async Task Missing_email_fails_without_calling_activecampaign()
    {
        var status = await Create().ExecuteAsync(Context(ValidRecord(v => v.Remove("email"))));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Empty(_handler.Requests);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("email"));
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("jane@localhost")]
    [InlineData("Jane <jane@example.com>")]
    [InlineData("jane @example.com")]
    public async Task Invalid_email_fails_without_calling_activecampaign(string email)
    {
        var status = await Create().ExecuteAsync(Context(ValidRecord(v => v["email"] = email)));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Empty(_handler.Requests);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains(email)); // the address is personal data and is never logged
    }

    [Theory]
    [InlineData(false)]
    [InlineData("False")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Consent_not_given_completes_without_calling_activecampaign(object? consent)
    {
        var status = await Create().ExecuteAsync(Context(ValidRecord(v => v["newsletterConsent"] = consent)));

        Assert.Equal(WorkflowExecutionStatus.Completed, status); // declining is the submitter's choice, not a failed entry
        Assert.Empty(_handler.Requests);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("not ticked"));
    }

    [Fact]
    public async Task An_unticked_checkbox_with_no_stored_value_counts_as_no_consent()
    {
        var status = await Create().ExecuteAsync(Context(ValidRecord(v => v.Remove("newsletterConsent"))));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
        Assert.Empty(_handler.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData("True")]
    [InlineData("on")]
    public async Task Consent_given_subscribes(object consent)
    {
        // bool at submit time; a string ("True") on a record reloaded for a backoffice re-run.
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk);

        var status = await Create().ExecuteAsync(Context(ValidRecord(v => v["newsletterConsent"] = consent)));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
        Assert.Equal(2, _handler.Requests.Count);
    }

    [Fact]
    public async Task A_consent_alias_that_is_not_on_the_form_fails_loudly()
    {
        // Otherwise a typo reads as "nobody ever consents" and the list silently never grows.
        var sut = Create(configure: w => w.ConsentFieldAlias = "newsletterConsnet");

        var status = await sut.ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Empty(_handler.Requests);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("newsletterConsnet"));
    }

    [Fact]
    public async Task No_consent_alias_subscribes_without_a_consent_check()
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk);
        var sut = Create(configure: w => w.ConsentFieldAlias = "");

        var status = await sut.ExecuteAsync(Context(ValidRecord(v => v["newsletterConsent"] = false)));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
        Assert.Equal(2, _handler.Requests.Count);
    }

    [Fact]
    public async Task An_unsaved_email_alias_setting_falls_back_to_email()
    {
        // Forms loads a setting that was never saved as "" — overwriting the property initialiser.
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk);
        var sut = Create(configure: w => w.EmailFieldAlias = "");

        var status = await sut.ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
    }

    [Fact]
    public async Task Contact_sync_failure_logs_status_and_body_and_does_not_add_to_the_list()
    {
        _handler.Respond(HttpStatusCode.UnprocessableEntity, """{"errors":[{"title":"Email address is invalid"}]}""");

        var status = await Create().ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Single(_handler.Requests); // contactLists must not be called without a contact id
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error
            && e.Message.Contains("422") && e.Message.Contains("Email address is invalid") && e.Message.Contains("contact/sync"));
    }

    [Fact]
    public async Task Contact_lists_failure_logs_status_and_body_and_fails()
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk)
            .Respond(HttpStatusCode.NotFound, """{"message":"No Result found for List with id 7"}""");

        var status = await Create().ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Equal(2, _handler.Requests.Count);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error
            && e.Message.Contains("404") && e.Message.Contains("No Result found") && e.Message.Contains("contactLists"));
    }

    [Theory]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("""{"contact":{}}""")]
    [InlineData("""{"contact":{"id":"abc"}}""")]
    [InlineData("[]")]
    public async Task An_unusable_sync_response_fails_without_adding_to_the_list(string body)
    {
        _handler.Respond(HttpStatusCode.OK, body);
        var context = Context(ValidRecord());

        var status = await Create().ExecuteAsync(context);

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Single(_handler.Requests);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task A_timeout_fails_and_is_surfaced_on_the_context()
    {
        var timeout = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 10 seconds elapsing.");
        _handler.Throw(timeout);
        var context = Context(ValidRecord());

        var status = await Create().ExecuteAsync(context);

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Same(timeout, context.Exception); // Forms raises it on WorkflowExecutionFailedNotification
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task A_network_error_fails()
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk).Throw(new HttpRequestException("Connection refused"));

        var status = await Create().ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("Connection refused"));
    }

    [Theory]
    [InlineData("", TestHelpers.ApiKey)]
    [InlineData(TestHelpers.BaseUrl, "")]
    [InlineData("example.api-us1.com/api/3/", TestHelpers.ApiKey)]
    [InlineData("ftp://example.api-us1.com/api/3/", TestHelpers.ApiKey)]
    public async Task Missing_configuration_fails_cleanly_without_calling_out(string baseUrl, string apiKey)
    {
        var sut = Create(baseUrl, apiKey);

        var status = await sut.ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Empty(_handler.Requests);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("not configured"));
        Assert.Single(sut.GetConfigurationErrors());
    }

    [Fact]
    public void A_configured_workflow_reports_no_configuration_errors() =>
        Assert.Empty(Create().GetConfigurationErrors());

    [Fact]
    public async Task The_api_key_never_appears_in_the_log_even_when_the_response_echoes_it()
    {
        // ActiveCampaign doesn't echo the token, but a proxy error page might. Success, list failure and exceptions
        // are all exercised so every log line the workflow can write is checked.
        _handler.Respond(HttpStatusCode.OK, SyncOk)
            .Respond(HttpStatusCode.Forbidden, $$"""{"message":"Invalid token {{TestHelpers.ApiKey}}"}""");
        await Create().ExecuteAsync(Context(ValidRecord()));

        _handler.Respond(HttpStatusCode.OK, "{\"contact\":{\"token\":\"" + TestHelpers.ApiKey + "\"}}");
        await Create().ExecuteAsync(Context(ValidRecord()));

        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk);
        await Create().ExecuteAsync(Context(ValidRecord()));

        _handler.Throw(new HttpRequestException("boom"));
        await Create().ExecuteAsync(Context(ValidRecord()));

        Assert.NotEmpty(_logger.Entries);
        Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains(TestHelpers.ApiKey));
        Assert.Contains(_logger.Entries, e => e.Message.Contains("[redacted]"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("7.5")]
    public void ValidateSettings_requires_a_positive_numeric_list_id(string listId)
    {
        var sut = Create(configure: w => w.ListId = listId);

        Assert.Contains("List ID", Assert.Single(sut.ValidateSettings()).Message);
    }

    [Theory]
    [InlineData("7")]
    [InlineData(" 12 ")]
    public void ValidateSettings_accepts_a_numeric_list_id(string listId) =>
        Assert.Empty(Create(configure: w => w.ListId = listId).ValidateSettings());

    [Fact]
    public async Task An_invalid_list_id_that_slipped_past_validation_fails_without_calling_out()
    {
        var status = await Create(configure: w => w.ListId = "").ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Tags_are_added_one_call_each_in_order_after_the_subscription()
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk)
            .Respond(HttpStatusCode.Created, TagOk).Respond(HttpStatusCode.Created, TagOk);
        var sut = Create(configure: w => w.TagIds = "12,34");

        var status = await sut.ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
        Assert.Equal(
            new[]
            {
                "https://example.api-us1.com/api/3/contact/sync",
                "https://example.api-us1.com/api/3/contactLists",
                "https://example.api-us1.com/api/3/contactTags",
                "https://example.api-us1.com/api/3/contactTags",
            },
            _handler.Requests.Select(r => r.Uri.ToString()));

        var tags = _handler.Requests.Skip(2).ToList();
        Assert.NotEmpty(tags);
        Assert.All(tags, r =>
        {
            Assert.Equal(HttpMethod.Post, r.Method);
            Assert.Equal(TestHelpers.ApiKey, r.ApiToken);
            Assert.Equal("application/json", r.ContentType);
        });
        var bodies = tags.Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("contactTag")).ToList();
        Assert.Equal(new[] { 113L, 113L }, bodies.Select(b => b.GetProperty("contact").GetInt64())); // the id comes from the contact/sync response
        Assert.Equal(new[] { 12L, 34L }, bodies.Select(b => b.GetProperty("tag").GetInt64()));
    }

    [Fact]
    public async Task Tag_ids_tolerate_whitespace_and_are_de_duplicated()
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk)
            .Respond(HttpStatusCode.OK, TagOk).Respond(HttpStatusCode.OK, TagOk);
        var sut = Create(configure: w => w.TagIds = "  34 , 12,34 ,, 12 , ");

        var status = await sut.ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
        Assert.Equal(
            new[] { 34L, 12L },
            _handler.Requests.Skip(2)
                .Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("contactTag").GetProperty("tag").GetInt64()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_tag_ids_setting_makes_no_tag_calls(string tagIds)
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk);
        var sut = Create(configure: w => w.TagIds = tagIds);

        var status = await sut.ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
        Assert.Equal(2, _handler.Requests.Count);
        Assert.DoesNotContain(_handler.Requests, r => r.Uri.AbsolutePath.EndsWith("contactTags"));
    }

    [Fact]
    public async Task A_failing_tag_is_logged_as_a_warning_and_the_rest_are_still_tried()
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk)
            .Respond(HttpStatusCode.UnprocessableEntity, $$"""{"errors":[{"title":"Tag not found"}],"echo":"{{TestHelpers.ApiKey}}"}""")
            .Throw(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 10 seconds elapsing."))
            .Respond(HttpStatusCode.Created, TagOk);
        var sut = Create(configure: w => w.TagIds = "12, 34, 56");
        var context = Context(ValidRecord());

        var status = await sut.ExecuteAsync(context);

        Assert.Equal(WorkflowExecutionStatus.Completed, status); // the contact is already subscribed
        Assert.Null(context.Exception);
        Assert.Equal(5, _handler.Requests.Count); // every tag is attempted
        Assert.Contains("56", _handler.Requests[4].Body);

        Assert.DoesNotContain(_logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning
            && e.Message.Contains("422") && e.Message.Contains("Tag not found") && e.Message.Contains("contactTags")
            && e.Message.Contains("12") && e.Message.Contains(TestHelpers.RecordId.ToString()) && e.Message.Contains("[redacted]"));
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("34") && e.Message.Contains("Timeout"));
        Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains(TestHelpers.ApiKey));
    }

    [Fact]
    public async Task A_network_error_on_a_tag_still_completes()
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk).Respond(HttpStatusCode.OK, ListOk)
            .Throw(new HttpRequestException("Connection refused"));
        var sut = Create(configure: w => w.TagIds = "12");

        var status = await sut.ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("Connection refused"));
    }

    [Fact]
    public async Task A_contact_lists_failure_fails_and_makes_no_tag_calls()
    {
        _handler.Respond(HttpStatusCode.OK, SyncOk)
            .Respond(HttpStatusCode.NotFound, """{"message":"No Result found for List with id 7"}""");
        var sut = Create(configure: w => w.TagIds = "12, 34");

        var status = await sut.ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Equal(2, _handler.Requests.Count);
        Assert.DoesNotContain(_handler.Requests, r => r.Uri.AbsolutePath.EndsWith("contactTags"));
    }

    [Fact]
    public async Task Consent_not_given_makes_no_tag_calls()
    {
        var sut = Create(configure: w => w.TagIds = "12, 34");

        var status = await sut.ExecuteAsync(Context(ValidRecord(v => v["newsletterConsent"] = false)));

        Assert.Equal(WorkflowExecutionStatus.Completed, status);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Missing_email_makes_no_tag_calls()
    {
        var sut = Create(configure: w => w.TagIds = "12");

        var status = await sut.ExecuteAsync(Context(ValidRecord(v => v.Remove("email"))));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Empty(_handler.Requests);
    }

    [Theory]
    [InlineData("abc", "'abc'")]
    [InlineData("12, 0", "'0'")]
    [InlineData("-3", "'-3'")]
    [InlineData("12, 7.5, x", "'7.5', 'x'")]
    [InlineData("12 34", "'12 34'")]
    public void ValidateSettings_rejects_invalid_tag_ids_and_names_them(string tagIds, string named)
    {
        var sut = Create(configure: w => w.TagIds = tagIds);

        var message = Assert.Single(sut.ValidateSettings()).Message;
        Assert.Contains("Tag IDs", message);
        Assert.Contains(named, message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12")]
    [InlineData(" 12 , 34, 12 ,")]
    public void ValidateSettings_accepts_blank_or_numeric_tag_ids(string tagIds) =>
        Assert.Empty(Create(configure: w => w.TagIds = tagIds).ValidateSettings());

    [Fact]
    public async Task Invalid_tag_ids_that_slipped_past_validation_fail_without_calling_out()
    {
        var status = await Create(configure: w => w.TagIds = "12, nope").ExecuteAsync(Context(ValidRecord()));

        Assert.Equal(WorkflowExecutionStatus.Failed, status);
        Assert.Empty(_handler.Requests);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("Tag IDs"));
    }
}
