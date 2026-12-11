using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Moq;
using Umbraco.Community.FormsSpamGuard.Configuration;
using Umbraco.Community.FormsSpamGuard.FieldTypes;
using Umbraco.Community.FormsSpamGuard.Signals;
using Umbraco.Community.FormsSpamGuard.Tokens;
using Umbraco.Forms.Core.Models;
using Umbraco.Forms.Core.Services;
using Xunit;

namespace Umbraco.Community.FormsSpamGuard.Tests;

public class SpamGuardFieldTests
{
    private static readonly Guid FieldId = new("11111111-1111-1111-1111-111111111111");

    private readonly SpamGuardTokenService _tokenService = TestHelpers.CreateTokenService();

    private SpamGuardField CreateField(
        DateTimeOffset? now = null,
        ILogger<SpamGuardField>? logger = null,
        params ISpamSignal[] signals) =>
        new(
            _tokenService,
            signals.Length > 0
                ? signals
                : [new DecoyFieldSignal(), new SubmissionTimingSignal(), new JavaScriptTokenSignal(_tokenService)],
            logger ?? NullLogger<SpamGuardField>.Instance,
            Options.Create(new FormsSpamGuardOptions()),
            new TestHelpers.FixedTimeProvider(now ?? TestHelpers.Now));

    private static HttpContext CreateRequest(Dictionary<string, string> postedValues)
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = "application/x-www-form-urlencoded";
        context.Request.Form = new FormCollection(
            postedValues.ToDictionary(x => x.Key, x => new StringValues(x.Value)));
        return context;
    }

    private IEnumerable<string> Validate(SpamGuardField field, HttpContext context) =>
        Validate(field, context, new Form { Name = "Contact", Id = Guid.NewGuid() });

    private IEnumerable<string> Validate(SpamGuardField field, HttpContext context, Form form) =>
        field.ValidateField(
            form,
            new Field { Id = FieldId, Caption = "Spam guard" },
            [],
            context,
            Mock.Of<IPlaceholderParsingService>(),
            Mock.Of<IFieldTypeStorage>());

    /// <summary>Builds a form whose <see cref="Form.AllFields"/> includes the spam guard field plus the given ones.</summary>
    private static Form CreateFormWithFields(params Field[] otherFields)
    {
        var container = new FieldsetContainer
        {
            Fields = [new Field { Id = FieldId, Caption = "Spam guard" }, ..otherFields],
        };
        var fieldSet = new FieldSet { Containers = [container] };
        var page = new Page { FieldSets = [fieldSet] };

        return new Form { Name = "Contact", Id = Guid.NewGuid(), Pages = [page] };
    }

    [Fact]
    public void Accepts_a_clean_submission()
    {
        SpamGuardField field = CreateField();
        SpamGuardToken token = TestHelpers.CreateToken(renderedUtc: TestHelpers.Now.AddSeconds(-20));

        HttpContext context = CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = _tokenService.Protect(token),
        });

        Assert.Empty(Validate(field, context));
    }

    [Fact]
    public void Rejects_a_submission_with_no_token_at_all()
    {
        // This is the shape of a bot posting straight to the endpoint without rendering the form.
        Assert.Single(Validate(CreateField(), CreateRequest([])));
    }

    [Fact]
    public void Distinguishes_an_absent_token_from_one_it_cannot_unprotect()
    {
        // Both reject, but they mean opposite things: absent is ordinary bot traffic, unreadable is very likely
        // a Data Protection key problem that is rejecting every genuine submission. The visitor sees the same
        // generic message either way; the log must not.
        var logger = new CapturingLogger();
        SpamGuardField field = CreateField(logger: logger);

        Validate(field, CreateRequest([]));
        Validate(field, CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = "not-a-real-protected-value",
        }));

        Assert.Equal(2, logger.Messages.Count);
        Assert.Contains("TokenAbsent", logger.Messages[0]);
        Assert.Contains("No token was posted", logger.Messages[0]);
        Assert.Contains("TokenUnreadable", logger.Messages[1]);
        Assert.Contains("Data Protection keys are shared", logger.Messages[1]);
        Assert.NotEqual(logger.Messages[1], logger.Messages[0]);
    }

    [Fact]
    public void Rejects_a_submission_whose_token_was_tampered_with()
    {
        SpamGuardField field = CreateField();
        var protectedToken = _tokenService.Protect(TestHelpers.CreateToken());

        HttpContext context = CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = protectedToken[..^4] + "AAAA",
        });

        Assert.Single(Validate(field, context));
    }

    [Fact]
    public void Treats_a_whitespace_only_token_as_absent_rather_than_an_infrastructure_alarm()
    {
        // TryUnprotect treats whitespace as absent, so posting " " must not raise the "check your Data
        // Protection keys" alarm that operators are told to read as a live outage.
        var logger = new CapturingLogger();
        SpamGuardField field = CreateField(logger: logger);

        Assert.Single(Validate(field, CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = "   ",
        })));

        Assert.Contains("TokenAbsent", Assert.Single(logger.Messages));
    }

    [Fact]
    public void Records_the_signal_name_as_a_filterable_property()
    {
        // The log line is the only record a rejected submission leaves, so the signal has to be greppable.
        var logger = new CapturingLogger();
        SpamGuardField field = CreateField(logger: logger);

        SpamGuardToken token = TestHelpers.CreateToken(renderedUtc: TestHelpers.Now.AddSeconds(-20));
        Validate(field, CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = _tokenService.Protect(token),
            [token.DecoyFieldName] = "spam",
        }));

        Assert.Contains(nameof(DecoyFieldSignal), Assert.Single(logger.Messages));
    }

    [Fact]
    public void Scopes_the_fill_duration_per_field()
    {
        // Two guards on one form must not overwrite each other's recorded duration.
        SpamGuardField field = CreateField();
        field.SaveFillDuration = "True";

        var otherFieldId = new Guid("22222222-2222-2222-2222-222222222222");
        SpamGuardToken token = TestHelpers.CreateToken(renderedUtc: TestHelpers.Now.AddSeconds(-42));
        HttpContext context = CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = _tokenService.Protect(token),
        });

        Assert.Empty(Validate(field, context));

        // The other field never ran, so it must not inherit this field's duration.
        Assert.Empty(field.ConvertToRecord(new Field { Id = otherFieldId }, [], context));
        Assert.Equal("42.0s", Assert.Single(field.ConvertToRecord(new Field { Id = FieldId }, [], context)));
    }

    [Fact]
    public void Returns_the_same_generic_message_whichever_signal_trips()
    {
        // A bot must not be able to tell which check caught it by reading the response.
        SpamGuardField field = CreateField();

        var tooFast = CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = _tokenService.Protect(TestHelpers.CreateToken()),
        });

        SpamGuardToken decoyToken = TestHelpers.CreateToken(renderedUtc: TestHelpers.Now.AddSeconds(-20));
        var decoyFilled = CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = _tokenService.Protect(decoyToken),
            [decoyToken.DecoyFieldName] = "spam",
        });

        Assert.Equivalent(Validate(field, decoyFilled), Validate(field, tooFast), strict: true);
    }

    [Fact]
    public void Uses_the_configured_error_message_when_one_is_set()
    {
        SpamGuardField field = CreateField();
        field.ErrorMessage = "Sorry, please try again.";

        Assert.Equal("Sorry, please try again.", Assert.Single(Validate(field, CreateRequest([]))));
    }

    [Fact]
    public void Skips_signals_the_editor_disabled()
    {
        SpamGuardField field = CreateField();
        field.EnableTimingCheck = "False";

        // Submitted instantly, which the timing signal would reject were it enabled.
        HttpContext context = CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = _tokenService.Protect(TestHelpers.CreateToken()),
        });

        Assert.Empty(Validate(field, context));
    }

    [Fact]
    public void Lets_everything_through_when_every_signal_is_disabled()
    {
        // An inert field is a deliberate configuration, not a reason to fail closed and block the whole form.
        SpamGuardField field = CreateField();
        field.EnableDecoyField = "False";
        field.EnableTimingCheck = "False";
        field.RequireJavaScript = "False";

        Assert.Empty(Validate(field, CreateRequest([])));
    }

    [Fact]
    public void Does_not_include_submitted_values_in_the_rejection_log_by_default()
    {
        var logger = new CapturingLogger();
        SpamGuardField field = CreateField(logger: logger);
        var nameField = new Field { Id = Guid.NewGuid(), Caption = "Name" };
        Form form = CreateFormWithFields(nameField);

        Validate(field, CreateRequest(new Dictionary<string, string>
        {
            [nameField.Id.ToString()] = "Cheap viagra, click here",
        }), form);

        Assert.DoesNotContain("Cheap viagra", Assert.Single(logger.Messages));
    }

    [Fact]
    public void Includes_submitted_values_in_the_rejection_log_when_enabled()
    {
        var logger = new CapturingLogger();
        SpamGuardField field = CreateField(logger: logger);
        field.LogRejectedSubmissionValues = "True";

        var nameField = new Field { Id = Guid.NewGuid(), Caption = "Name" };
        var emailField = new Field { Id = Guid.NewGuid(), Caption = "Email" };
        Form form = CreateFormWithFields(nameField, emailField);

        Validate(field, CreateRequest(new Dictionary<string, string>
        {
            [nameField.Id.ToString()] = "John Bot",
            [emailField.Id.ToString()] = "bot@spam.example",
        }), form);

        var message = Assert.Single(logger.Messages);
        Assert.Contains("Name: 'John Bot'", message);
        Assert.Contains("Email: 'bot@spam.example'", message);
    }

    [Fact]
    public void Excludes_fields_the_editor_marked_as_containing_sensitive_data()
    {
        var logger = new CapturingLogger();
        SpamGuardField field = CreateField(logger: logger);
        field.LogRejectedSubmissionValues = "True";

        var nameField = new Field { Id = Guid.NewGuid(), Caption = "Name" };
        var ssnField = new Field { Id = Guid.NewGuid(), Caption = "Social Security Number", ContainsSensitiveData = true };
        Form form = CreateFormWithFields(nameField, ssnField);

        Validate(field, CreateRequest(new Dictionary<string, string>
        {
            [nameField.Id.ToString()] = "John Bot",
            [ssnField.Id.ToString()] = "123-45-6789",
        }), form);

        var message = Assert.Single(logger.Messages);
        Assert.Contains("Name: 'John Bot'", message);
        Assert.DoesNotContain("123-45-6789", message);
    }

    [Fact]
    public void Logs_an_acceptance_when_every_signal_passes()
    {
        // A rejection was otherwise the only outcome that left a trace, which made "nothing logged" ambiguous
        // between "this passed" and "this field never ran at all" (wrong page, wrong fieldset, config error).
        var logger = new CapturingLogger();
        SpamGuardField field = CreateField(logger: logger);

        SpamGuardToken token = TestHelpers.CreateToken(renderedUtc: TestHelpers.Now.AddSeconds(-20));
        Assert.Empty(Validate(field, CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = _tokenService.Protect(token),
        })));

        var message = Assert.Single(logger.Messages);
        Assert.Contains("accepted", message);
        Assert.Contains("Passed", message);
    }

    [Fact]
    public void Logs_an_acceptance_when_every_signal_is_disabled()
    {
        var logger = new CapturingLogger();
        SpamGuardField field = CreateField(logger: logger);
        field.EnableDecoyField = "False";
        field.EnableTimingCheck = "False";
        field.RequireJavaScript = "False";

        Assert.Empty(Validate(field, CreateRequest([])));

        var message = Assert.Single(logger.Messages);
        Assert.Contains("accepted", message);
        Assert.Contains("AllSignalsDisabled", message);
    }

    [Fact]
    public void Evaluates_signals_in_order_and_stops_at_the_first_failure()
    {
        var recorder = new RecordingSignal();
        SpamGuardField field = CreateField(signals: [new AlwaysFailsSignal(), recorder]);

        HttpContext context = CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = _tokenService.Protect(TestHelpers.CreateToken()),
        });

        Assert.Single(Validate(field, context));
        Assert.False(recorder.WasEvaluated, "a later signal should not run once an earlier one has rejected");
    }

    [Fact]
    public void Does_not_let_an_editor_mark_the_field_mandatory_or_regex_validated()
    {
        // The field posts no value under its own key, so Forms' built-in mandatory check could never pass for it.
        // Leaving the base class default of SupportsMandatory = true would expose a checkbox that does nothing
        // today and would make the form unsubmittable if this type were ever routed through base.ValidateField.
        SpamGuardField field = CreateField();

        Assert.False(field.SupportsMandatory);
        Assert.False(field.SupportsRegex);
    }

    [Fact]
    public void Default_decoy_label_is_inert_to_browser_autofill()
    {
        // Autofill reads nearby label text. A label like "Confirm email address" would invite a browser or
        // password manager to fill the decoy and get a real visitor's submission rejected.
        var label = CreateField().ResolveSettings().DecoyFieldLabel.ToLowerInvariant();

        foreach (var token in new[]
                 {
                     "email", "name", "phone", "tel", "address", "city", "zip", "postal",
                     "country", "company", "organi", "url", "website", "homepage", "card",
                     "username", "password",
                 })
        {
            Assert.DoesNotContain(token, label); // '{token}' is browser autofill vocabulary
        }
    }

    [Fact]
    public void ResolveSettings_falls_back_to_defaults_for_untouched_toggles()
    {
        // Forms stores an untouched toggle as an empty string. The decoy and timing checks must default to on,
        // and RequireJavaScript to off, rather than all collapsing to false.
        SpamGuardFieldSettings settings = CreateField().ResolveSettings();

        Assert.True(settings.EnableDecoyField);
        Assert.True(settings.EnableTimingCheck);
        Assert.False(settings.RequireJavaScript);
        Assert.Equal(TimeSpan.FromSeconds(3), settings.MinimumFillTime);
        Assert.Equal(TimeSpan.FromHours(2), settings.MaximumFormAge);
    }

    [Fact]
    public void ResolveSettings_parses_numbers_invariantly()
    {
        // Forms persists slider values in the invariant culture; parsing under a comma-decimal culture must not
        // silently fall back to the default.
        SpamGuardField field = CreateField();
        field.MinimumFillSeconds = "7.5";

        Assert.Equal(TimeSpan.FromSeconds(7.5), field.ResolveSettings().MinimumFillTime);
    }

    [Fact]
    public void StoresData_follows_the_save_fill_duration_setting()
    {
        SpamGuardField field = CreateField();
        Assert.False(field.StoresData);

        field.SaveFillDuration = "True";
        Assert.True(field.StoresData);
    }

    [Fact]
    public void Records_the_fill_duration_when_asked_to()
    {
        SpamGuardField field = CreateField();
        field.SaveFillDuration = "True";

        SpamGuardToken token = TestHelpers.CreateToken(renderedUtc: TestHelpers.Now.AddSeconds(-42));
        HttpContext context = CreateRequest(new Dictionary<string, string>
        {
            [FieldId + Constants.FormKeys.TokenSuffix] = _tokenService.Protect(token),
        });

        Assert.Empty(Validate(field, context));

        Assert.Equal("42.0s", Assert.Single(field.ConvertToRecord(new Field { Id = FieldId }, [], context)));
    }

    /// <summary>Captures formatted log messages so tests can assert on what an operator would actually see.</summary>
    private sealed class CapturingLogger : ILogger<SpamGuardField>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    private sealed class AlwaysFailsSignal : ISpamSignal
    {
        public string Name => nameof(AlwaysFailsSignal);
        public int Order => 1;
        public bool IsEnabled(SpamGuardFieldSettings settings) => true;
        public SpamSignalResult Evaluate(SpamSignalContext context) => SpamSignalResult.Fail("always");
    }

    private sealed class RecordingSignal : ISpamSignal
    {
        public bool WasEvaluated { get; private set; }
        public string Name => nameof(RecordingSignal);
        public int Order => 2;
        public bool IsEnabled(SpamGuardFieldSettings settings) => true;

        public SpamSignalResult Evaluate(SpamSignalContext context)
        {
            WasEvaluated = true;
            return SpamSignalResult.Pass();
        }
    }
}
