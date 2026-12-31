# EventEase

EventEase is an event management web application built with **Blazor** (.NET 8, Interactive Server
render mode) for the course *Blazor for Front-End Development* (Microsoft Full-Stack Developer
specialization on Coursera).

It manages a catalogue of community events: an **Event Card** component with two-way data binding,
client-side **routing** with parameters and a friendly 404 page, a **registration form** validated
with data annotations plus server-side business rules, **per-user session state**, and an
**attendance board** that tracks who showed up.

## Features

- **Event catalogue** (`/events`): search, category and date filters; each event is rendered by the
  reusable `EventCard` component.
- **Event Card** (`Components/Shared/EventCard.razor`): one component, two modes.
  - Read-only mode displays title, description, category, date, location, capacity and price.
  - Editable mode binds every field (title, description, category, start date, location, capacity,
    price, published flag) with `InputText`, `InputTextArea`, `InputSelect`, `InputDate`,
    `InputNumber` and `InputCheckbox`. The child raises `EventChanged` after each change, so a
    parent page can use `<EventCard @bind-Event="draft" />` and receive the updates live.
- **Create / edit an event** (`/events/new`, `/events/{id}/edit`): the editable card is wrapped in an
  `EditForm` with `DataAnnotationsValidator`; a preview panel shows the parent's copy of the model
  updating as you type, which proves the two-way binding works.
- **Event details** (`/events/{id}`): read-only card, seats booked versus capacity, remaining seats,
  and actions to register, edit or open the attendance board. An unknown id shows an
  "Event not found" panel instead of crashing.
- **Registration** (`/events/{id}/register`): validated sign-up form (full name, email,
  organisation, seats, ticket type, accessibility support, notes, code of conduct). It handles both
  field-level validation and business-rule failures returned by the service (event full, duplicate
  email, draft event, unknown event).
- **Session state** (`/session`): a scoped `UserSession` service remembers, for the length of the
  user's circuit, who registered during this session (name, email, reference), the last event
  opened, a page-view counter and a short activity trail. The header shows "Guest session" or
  "Signed in as ...". State survives navigation between pages and is isolated per user.
- **Attendance board** (`/events/{id}/check-in`): lists registrations for an event, lets an
  organiser check in or undo a check-in, and computes an attendance report (registered seats,
  checked-in seats, registrations present, attendance rate) with a progress bar. The row of the
  attendee who registered in the current session is marked "You".
- **Routing error handling**: unmatched URLs and URLs that violate a route constraint (for example
  `/events/abc` where the route requires an `int`) land on a custom 404 page that explains what
  happened and lists the valid routes.

## Technology

- .NET 8, ASP.NET Core Razor Components (Blazor Web App), Interactive Server render mode.
- C# 12, nullable reference types enabled.
- Plain CSS (`wwwroot/app.css`), no external UI library, no JavaScript beyond the Blazor framework
  script.
- Data is stored in memory (singleton services seeded with sample events and registrations), so the
  app needs no database and resets when the server restarts.

## Project structure

```text
event-ease/
├── README.md
├── REFLECTION.md                         # How Copilot helped at each step
└── EventEase/
    ├── EventEase.csproj
    ├── Program.cs                        # Service registration and pipeline
    ├── appsettings.json
    ├── Properties/launchSettings.json
    ├── Models/
    │   ├── EventItem.cs                  # Event model + data annotations
    │   ├── RegistrationRequest.cs        # Sign-up form model + cross-field rules
    │   └── Attendee.cs                   # Confirmed registration
    ├── Services/
    │   ├── EventService.cs               # IEventService + in-memory catalogue
    │   ├── RegistrationService.cs        # IRegistrationService + business rules
    │   ├── AttendanceService.cs          # IAttendanceService + attendance report
    │   └── UserSession.cs                # Scoped per-user session state
    ├── Components/
    │   ├── App.razor                     # HTML shell, stylesheet, InteractiveServer
    │   ├── Routes.razor                  # Router
    │   ├── _Imports.razor
    │   ├── Layout/
    │   │   ├── MainLayout.razor          # Header with session chip, body, footer
    │   │   └── NavMenu.razor             # NavLinks
    │   ├── Shared/
    │   │   └── EventCard.razor           # Event Card with two-way binding
    │   └── Pages/
    │       ├── Home.razor                # /
    │       ├── Events.razor              # /events (catalogue with filters)
    │       ├── EventDetails.razor        # /events/{EventId:int}
    │       ├── EventEdit.razor           # /events/new and /events/{EventId:int}/edit
    │       ├── Register.razor            # /events/{EventId:int}/register
    │       ├── CheckIn.razor             # /events/{EventId:int}/check-in
    │       ├── SessionState.razor        # /session
    │       └── NotFound.razor            # /{*catchAll} custom 404
    └── wwwroot/
        └── app.css
```

## How to run

Prerequisites: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (8.0 or later).

```bash
cd EventEase
dotnet restore
dotnet run
```

Then open the URL printed in the terminal (by default `http://localhost:5180`, or the HTTPS profile
`https://localhost:7180` with `dotnet run --launch-profile https`).

A quick tour:

1. Open `/events` and filter the catalogue.
2. Open an event, then **Edit event**: type in the card and watch the live preview and the
   "Parent value of ..." lines change.
3. Register on `/events/1/register`, first submitting the empty form to see the validation
   messages, then filling it in. The confirmation shows your reference and the header switches to
   "Signed in as ...".
4. Open the attendance board, check the new attendee in, and watch the counters and the attendance
   rate update.
5. Visit `/session` to see the session state, then `/does-not-exist` or `/events/abc` to see the
   custom routing error page.

## Routes

| Route | Page | Purpose |
| --- | --- | --- |
| `/` | `Home.razor` | Landing page and next published events |
| `/events` | `Events.razor` | Catalogue with search, category and date filters |
| `/events/new` | `EventEdit.razor` | Create an event with the editable Event Card |
| `/events/{EventId:int}` | `EventDetails.razor` | Event details, availability, actions |
| `/events/{EventId:int}/edit` | `EventEdit.razor` | Edit an event, live two-way binding preview |
| `/events/{EventId:int}/register` | `Register.razor` | Validated sign-up form |
| `/events/{EventId:int}/check-in` | `CheckIn.razor` | Attendance board and report |
| `/session` | `SessionState.razor` | Per-user session state and activity trail |
| `/{*catchAll}` | `NotFound.razor` | Routing error page (404) |

## How the rubric criteria are covered

| Criterion (5 pts each) | Where it is implemented |
| --- | --- |
| GitHub repository for the project | The `coursera/event-ease` folder is published in a public GitHub repository together with this README and `REFLECTION.md`. |
| Copilot used to generate the base Event Card with fields and two-way binding | `Components/Shared/EventCard.razor`: the card takes an `Event` parameter and an `EventChanged` callback; every input uses `@bind-Value="Event.X"` with `@bind-Value:after="NotifyChangedAsync"`. Parents write `<EventCard @bind-Event="draft" />` (`EventEdit.razor`), and the preview column shows the parent model changing in real time. The step is described in `REFLECTION.md`. |
| Routing implemented and debugged | `Components/Routes.razor` and the `@page` routes in `Pages/`. Parameters are constrained (`/events/{EventId:int}`); details, edit, register and check-in pages look up the id and render an "Event not found" panel when the event does not exist; `NotFound.razor` (`@page "/{*catchAll}"`) catches every unmatched URL and route-constraint failure with a friendly 404 page. `NavLink` highlights the active section. |
| Optimized application: input validation and routing errors | Validation: data annotations on `EventItem` and `RegistrationRequest`, `DataAnnotationsValidator`, `ValidationMessage` and `ValidationSummary` in the forms, plus `IValidatableObject` cross-field rules (accessibility note required when support is requested; student tickets limited to five seats). Server-side guards repeat the checks in `EventEdit.SaveAsync` (including capacity not below booked seats) and in `InMemoryRegistrationService.Register` (event exists, published, seats remaining, no duplicate email). Performance and robustness: events are copied on read/write to avoid shared-state bugs, lists are computed once per filter change, input search filters on every keystroke with `@bind:event="oninput"`, collections are locked for thread safety, the session activity trail is bounded. |
| Advanced features: registration form with validation, session state, attendance tracking | `Register.razor` + `RegistrationRequest.cs` + `RegistrationService.cs`; `UserSession.cs` (scoped per circuit) surfaced in `MainLayout.razor`, `SessionState.razor` and the "You" marker in `CheckIn.razor`; `CheckIn.razor` + `AttendanceService.cs` with check-in, undo, counters and attendance rate. |
| Brief summary of how Copilot helped at each step | `REFLECTION.md`, submitted with the project. |

## Validation rules at a glance

`EventItem` (Event Card): title 3-80 characters, description 10-400, category must be one of the
listed values, location 2-120, start date required, capacity 1-5000, price 0-100000.

`RegistrationRequest` (sign-up form): full name 2-100 characters, valid email address up to 200
characters, organisation required (up to 120), seats 1-10, ticket type required, code of conduct
must be accepted, notes up to 300 characters; if accessibility support is requested a note is
required; student tickets are limited to 5 seats.

Business rules in `InMemoryRegistrationService.Register`: unknown event rejected, draft events not
open for registration, seats limited to the remaining capacity, one registration per email address
per event.

## Known limits

- Data lives in memory only: restarting the server resets events, registrations and check-ins.
- There is no authentication: the attendance board is open to anyone who has the event URL, which
  is acceptable for a course project but would need an organiser role in production.
- Session state is tied to the Blazor circuit; refreshing the page starts a fresh session, which is
  the documented behaviour of scoped services in Blazor Server.
