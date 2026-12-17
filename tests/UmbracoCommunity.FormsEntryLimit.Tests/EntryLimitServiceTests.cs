using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core.Events;
using Umbraco.Forms.Core.Models;
using Umbraco.Forms.Core.Services;
using Umbraco.Forms.Core.Services.Notifications;
using Xunit;

namespace UmbracoCommunity.FormsEntryLimit.Tests;

public class EntryLimitServiceTests
{
    private static readonly Guid LimitFieldId = Guid.NewGuid();

    private static Field LimitField(string? maximum, string? message = null)
    {
        var settings = new Dictionary<string, string>();
        if (maximum is not null) settings["MaximumEntries"] = maximum;
        if (message is not null) settings["FullMessage"] = message;
        return new Field { Id = LimitFieldId, FieldTypeId = new Guid(Constants.FieldTypeId), Caption = "Limit", Settings = settings };
    }

    private static Form CreateForm(bool storeRecords = true, params Field[] fields)
    {
        var container = new FieldsetContainer { Fields = [new Field { Id = Guid.NewGuid(), Caption = "Name", Settings = new Dictionary<string, string>() }, ..fields] };
        var page = new Page { FieldSets = [new FieldSet { Containers = [container] }] };
        return new Form { Id = Guid.NewGuid(), Name = "Sign up", StoreRecordsLocally = storeRecords, Pages = [page] };
    }

    private static EntryLimitService CreateService(int entries, Form? form = null)
    {
        var records = new Mock<IRecordService>();
        records.Setup(x => x.GetRecordCount(It.IsAny<Form>())).Returns(entries);
        var forms = new Mock<IFormService>();
        if (form is not null) forms.Setup(x => x.Get(form.Id)).Returns(form);
        return new EntryLimitService(forms.Object, records.Object);
    }

    [Fact]
    public void Open_while_under_the_limit()
    {
        Assert.False(CreateService(2).GetStatus(CreateForm(true, LimitField("3"))).IsFull);
    }

    [Fact]
    public void Full_at_the_limit_with_the_editors_message()
    {
        EntryLimitStatus status = CreateService(3).GetStatus(CreateForm(true, LimitField("3", " All places taken. ")));

        Assert.True(status.IsFull);
        Assert.Equal("All places taken.", status.Message);
        Assert.Equal(LimitFieldId, status.FieldId);
    }

    [Fact]
    public void Falls_back_to_the_default_message()
    {
        Assert.Equal(Constants.DefaultFullMessage, CreateService(5).GetStatus(CreateForm(true, LimitField("3", "  "))).Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("lots")]
    [InlineData("-1")]
    public void No_usable_maximum_means_no_limit(string? maximum)
    {
        Assert.False(CreateService(100).GetStatus(CreateForm(true, LimitField(maximum))).IsFull);
    }

    [Fact]
    public void A_maximum_of_zero_closes_the_form()
    {
        Assert.True(CreateService(0).GetStatus(CreateForm(true, LimitField("0"))).IsFull);
    }

    [Fact]
    public void No_limit_without_stored_entries()
    {
        Assert.False(CreateService(100).GetStatus(CreateForm(false, LimitField("3"))).IsFull);
    }

    [Fact]
    public void Forms_without_the_field_are_open()
    {
        Assert.False(CreateService(100).GetStatus(CreateForm(true)).IsFull);
    }

    [Fact]
    public void Looks_the_form_up_by_id()
    {
        Form form = CreateForm(true, LimitField("1"));

        Assert.True(CreateService(1, form).GetStatus(form.Id).IsFull);
        Assert.False(CreateService(1, form).GetStatus(Guid.NewGuid()).IsFull);
    }

    [Fact]
    public void Handler_refuses_a_submission_to_a_full_form()
    {
        Form form = CreateForm(true, LimitField("2", "Full."));
        var modelState = new ModelStateDictionary();
        var handler = new EntryLimitValidationHandler(CreateService(2), NullLogger<EntryLimitValidationHandler>.Instance);

        handler.Handle(new FormValidateNotification(form, new EventMessages(), null!, modelState));

        Assert.False(modelState.IsValid);
        Assert.Equal("Full.", modelState[LimitFieldId.ToString()]!.Errors.Single().ErrorMessage);
    }

    [Fact]
    public void Handler_lets_a_submission_through_while_open()
    {
        var modelState = new ModelStateDictionary();
        var handler = new EntryLimitValidationHandler(CreateService(1), NullLogger<EntryLimitValidationHandler>.Instance);

        handler.Handle(new FormValidateNotification(CreateForm(true, LimitField("2")), new EventMessages(), null!, modelState));

        Assert.True(modelState.IsValid);
    }
}
