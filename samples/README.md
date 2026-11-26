# Instructor demonstrations: ConferenceTrip & PassBooking

These runnable examples deliberately **do not solve the students' WidgetOrder assignment**.
Project ConferenceTrip on screen; learners transfer the concepts to .NET Labs 1–5 and
TypeScript Labs 1–2, which retain OrderWorkflow, Validate/Price/Delivery, widget reservations
and Support/Policy/Tone. Never project a lab solution as the concept demo.

| Demo | Story | Local dashboard |
|---|---|---|
| [Completed ConferenceTrip](completed-workshop/README.md) | Five acts: travel estimates, manager wait/recovery, pass holds, durable concierge, rebooking draft | `completed-workshop\AppHost\AppHost.csproj` |
| [Conference pass race](order-stock-consistency/README.md) | Three passes; team uses two; twelve engineers race for the LAST pass | `order-stock-consistency\AppHost\AppHost.csproj` |
| [Source generator](source-generator/README.md) | Same trip estimate with class-based tasks, `[DurableTask]`, `AddAllGeneratedTasks()` and typed `Call…Async` methods | `source-generator\AppHost\AppHost.csproj` |
| [TypeScript ConferenceTrip](typescript-order-recovery/README.md) | Real JS orchestration, manager approval, SQLite pass hold and scripted rebooking activities | `typescript-order-recovery\AppHost\AppHost.csproj` |

The legacy directory names are retained to avoid breaking checkout paths. Their domain code
is travel, not an alias for OrderWorkflow. Only generic SQLite primitives and typed hosting
helpers are shared. See [instructor notes](../docs/instructor.md) and
[manual commands](../docs/implementation.md).
