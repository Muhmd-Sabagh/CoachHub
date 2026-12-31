# P28 — Default foods and exercises, changed per coach

**Roadmap:** [ROADMAP.md](../ROADMAP.md) § P28 · **Status:** Delivered 2026-12-31.
**Covers:** D8, §5, §17.

A coach changes or hides a default food or exercise for their own workspace. The default stays one shared row. Only what the coach changed is stored, so nothing is copied.

## How it behaves

- **The coach's version counts everywhere** for that coach and their clients: search, plans, plan totals, the diary, workouts, exports and PDFs. Other coaches and the Administrator see the default.
- **Plans that already use the entry follow the change**, as they do when a coach edits their own food. Diary entries and plans already sent keep the values they had.
- **Later corrections by the Administrator** reach every field the coach left alone.
- **Hiding** takes the entry out of searches and new plans. Plans that use it keep it.
- **Back to default** removes the coach's changes, their own units and their own video.
- Categories, muscle groups, equipment and the starter fitness tests stay with the Administrator.

## What changed

**Storage.** `FoodItemChange` and `ExerciseChange` hold one row per coach and entry. `Changed` lists the changed fields, so an emptied field differs from an unchanged one. Saving values equal to the default stores nothing. The entry keeps its id.

**Units.** `FoodUnit` rows can belong to a coach: a unit they added to a default food, or their name and size for a default unit (`ReplacesUnitId`). Plans keep pointing at the default unit's id.

**Reading.** `CoachCatalog.AsSeenAsync` applies the signed-in coach's version. Every read that shows or calculates with a food or exercise goes through it. Lists filter and sort on the coach's values in SQL.

**API.** Coaches use the existing `PUT` for a default entry, and `DELETE …/{id}/changes` to go back. Responses carry `isChanged`, and units carry `isDefault`. Lists take `scope=Changed`.

**Screens.** Foods and exercises: Edit, Hide or Show, and Back to default on default entries, a "Changed by me" filter, and a note in the dialog. In English and Arabic.

## Decisions

- **Nutrition is one group.** What a food is measured in and all its nutrients are kept together, so a coach's calories never mix with the Administrator's protein.
- **A default unit can be changed but not removed**, because plans may use it. A unit the coach added can be removed while no plan uses it.
- **The Administrator can't delete** a default entry that a coach changed, or change what such a food is measured in. They deactivate it or create a new one. The message doesn't say who changed it.
- **After a client moves to another coach**, their plans show the new coach's version or the default. A unit the previous coach added stays usable in those plans.
- **A coach's video** of a default exercise goes into their own library, and counts toward their storage.

## Known limits

- A coach can remove a default picture but not upload one, as with their own foods and exercises.

## Fixed on the way

Adding a unit to a stored food, or a secondary muscle or equipment to a stored exercise, was refused because the new row was taken for a changed one. Their ids are now marked as set by the application.

## Verification

- `CoachCatalogChangeTests`: every field is kept and shown (a field added later can't be forgotten), only changed fields are stored, and defaults stay untouched.
- `CoachCatalogTests` on SQL Server: two coaches and the Administrator change one food; plans, plan list, the client's day and search follow; hiding; going back; units after a client moves; exercises with their filters and workouts.
- `CatalogVideoTests`: a coach's own video, its isolation, and removal of the file.
- Browser smoke test in Arabic for the coach and the Administrator, on phone and desktop, and the actions by hand in English.

Migration: `CoachCatalogChanges` (four new tables; coach and replaced unit on `FoodUnits`).
