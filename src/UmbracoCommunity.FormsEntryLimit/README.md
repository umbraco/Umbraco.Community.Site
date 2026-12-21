# UmbracoCommunity.FormsEntryLimit

An Umbraco Forms **field type**, *Entry limit*, that closes a form once it has a set number of entries, so editors
don't have to take a full sign-up form down by hand.

## Using it

1. Add an *Entry limit* field anywhere on the form. It renders nothing for visitors.
2. Set *Maximum entries*, and optionally *Message when full* (otherwise "Sorry, this form is full and no longer takes
   entries.").
3. Make sure the form has *Store records locally* on. Without stored entries there's nothing to count, and the form
   never closes.

Once the form has that many entries:

- The Form block (`Views/Partials/Blocks/FormBlock.cshtml`) shows the message instead of the form.
- Anyone who opened the form before it filled up and submits afterwards is refused (`EntryLimitValidationHandler` on
  `FormValidateNotification`) and sees the message too.

Raising the maximum, removing the field or deleting entries opens the form again.

## Good to know

- Every stored entry counts, whatever its state (approved or not).
- Two submissions at the same moment can both get the last place, so a form can end up one or two over.
- Notifications or automations already set up on the form (e.g. an alert when the limit is reached) keep working.
- With more than one *Entry limit* field on a form, the lowest maximum wins.
- The form is only hidden where it's rendered through the Form block; a form rendered elsewhere still refuses
  submissions once full.

## Code

- `FieldTypes/EntryLimitField.cs`: the field type and its settings. Its id (`Constants.FieldTypeId`) is stored in form
  definitions, so never change it.
- `EntryLimitService.cs`: `IEntryLimitService.GetStatus(formId)` returns whether the form is full and the message.
- `EntryLimitValidationHandler.cs`: refuses submissions to a full form.
- `RegisterFormsEntryLimit.cs`: registers everything; adding the project reference is enough.

Tests are in `tests/UmbracoCommunity.FormsEntryLimit.Tests`.
