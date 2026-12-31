# How Microsoft Copilot helped at each step

This is a brief summary of how Copilot contributed to EventEase during the three activities of the
course, and what was reviewed and changed by hand afterwards.

## Step 1 - Generating the base Blazor code and the Event Card

I started from a short description of the domain: an event has a title, a description, a category,
a location, a start date, a capacity and a price, and it should appear as a card. Copilot proposed
the `EventItem` model with data annotations and a first version of `EventCard.razor` containing
plain HTML inputs. That draft was a block of markup without any way to send changes back to the
page that used it.

I asked Copilot for the canonical Blazor two-way binding pattern: a parameter for the model, a
paired `EventChanged` callback and `@bind-Event` on the parent side. It rewrote the card with
`InputText`, `InputTextArea`, `InputSelect`, `InputDate`, `InputNumber` and `InputCheckbox`
components, each bound with `@bind-Value` and an `@bind-Value:after` handler that raises
`EventChanged`. It also suggested the `ReadOnly` parameter so the same component could be reused
for display on the list and details pages and for editing on the edit page. I kept that idea and
added the live preview panel on the edit page so the binding could be checked visually.

## Step 2 - Debugging and optimizing: routing, validation and error handling

Copilot was most useful as a reviewer here. It pointed out that a route such as
`/events/{EventId:int}` only matches numbers, so `/events/abc` would fall through to the
framework's default message, and it proposed a catch-all page (`@page "/{*catchAll}"`) that shows a
friendly 404 with the list of valid routes. It also suggested looking the event up in the service
and rendering an "Event not found" panel on the pages that take an id (details, edit, register,
check-in) instead of risking a `NullReferenceException`.

For validation, Copilot expanded the data annotations and proposed the cross-field rules in
`IValidatableObject` (an accessibility note is required when support is requested, and student
tickets are capped). It also flagged that a form alone is not a guarantee: the edit page repeats
`Validator.TryValidateObject` before saving and refuses a capacity lower than the seats already
booked, and the registration service enforces capacity, duplicate email and draft events. Other
suggestions I adopted: returning copies instead of shared references from the in-memory services,
locking the shared lists, and keeping the session activity trail bounded.

## Step 3 - Building the full project: registration, session state and attendance

For the registration form, Copilot generated the `RegistrationRequest` model, the form markup with
`DataAnnotationsValidator`, `ValidationSummary` and per-field `ValidationMessage`, and the
confirmation view with the generated reference. It then proposed the `UserSession` scoped service to
hold the signed-in attendee, the active event and a small activity trail, and suggested showing the
identity in the layout header and marking the attendee's row as "You" on the attendance board.

For attendance tracking it produced the first version of `AttendanceService` and the report
record, and I refactored it so check-in state is stored once on the attendee record instead of in a
second list that could drift out of sync. The seeded events and registrations were drafted with
Copilot as well.

## What I checked by hand

Copilot occasionally invented helpers or mixed up which layer owned the data, so every snippet was
read, simplified and tested against the running application: binding propagation on the edit page,
validation messages for the empty form, the server-side errors for a full event and a duplicate
email, the 404 page for `/events/abc`, and the attendance counters after a check-in and an undo.

## Takeaway

Copilot was fastest at boilerplate (models, annotations, form markup, seed data) and at
remembering framework idioms such as the `Event`/`EventChanged` pair. The design decisions - what
belongs in a scoped service versus a singleton, where the business rules live, how errors should
look to the user - still needed a human review, and treating its first answer as a draft saved time
without lowering the quality bar.
