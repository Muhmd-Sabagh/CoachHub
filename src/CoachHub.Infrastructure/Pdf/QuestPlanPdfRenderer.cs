using System.Globalization;
using System.Reflection;
using CoachHub.Application.Common.Models;
using CoachHub.Application.DietPlanning;
using CoachHub.Application.Pdf;
using CoachHub.Application.WorkoutPlanning;
using CoachHub.Domain.WorkoutPlanning;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace CoachHub.Infrastructure.Pdf;

public sealed class QuestPlanPdfRenderer : IPlanPdfRenderer
{
    private const string FontFamily = "Noto Sans Arabic";
    private const string Ink = "#101828";
    private const string Muted = "#667085";
    private const string Border = "#E4E7EC";
    public QuestPlanPdfRenderer() => PdfFonts.Ensure();

    public byte[] RenderDiet(DietPlanResponse plan, PdfClientInfo? client, PdfBrand brand, PlanPdfLanguage language)
    {
        var colors = PdfColors.Of(brand.Color);
        return Document.Create(document => document.Page(page =>
        {
            ConfigurePage(page, language);
            page.Header().Element(container => Header(container,
                PdfLanguageText.Name(plan.NameEn, plan.NameAr, language),
                Kind(T(language, "Diet plan", "خطة غذائية"), plan.Revision, language), client, brand.Name, colors, language));
            page.Content().PaddingVertical(12).Column(column =>
            {
                column.Spacing(12);
                var variants = plan.Variants.Where(x => x.IsActiveForPdf).OrderBy(x => x.Order).ToArray();
                if (variants.Length == 1)
                    column.Item().Element(container => DietSummary(container, variants[0], colors, language));
                ActiveNotes(column, plan.Notes.Where(x => x.IsActive).Select(x => x.Text), colors, language);
                if (variants.Length == 0)
                    column.Item().Element(container => Empty(container, T(language,
                        "No variants are enabled for PDF output.", "لا يوجد نوع يوم مفعّل للعرض في ملف PDF."), language));
                foreach (var variant in variants)
                    column.Item().Element(container => DietVariant(container, variant, variants.Length > 1, colors, language));
            });
            page.Footer().Element(container => Footer(container, brand.Name, language));
        })).GeneratePdf();
    }

    public byte[] RenderWorkout(WorkoutPlanResponse plan, PdfClientInfo? client, PdfBrand brand, PlanPdfLanguage language)
    {
        var colors = PdfColors.Of(brand.Color);
        return Document.Create(document => document.Page(page =>
        {
            ConfigurePage(page, language);
            page.Header().Element(container => Header(container,
                PdfLanguageText.Name(plan.NameEn, plan.NameAr, language),
                Kind(T(language, "Workout plan", "خطة تدريبية"), plan.Revision, language), client, brand.Name, colors, language));
            page.Content().PaddingVertical(12).Column(column =>
            {
                column.Spacing(12);
                column.Item().Element(container => WorkoutSummary(container, plan, colors, language));
                ActiveNotes(column, plan.Notes.Where(x => x.IsActive).Select(x => x.Text), colors, language);
                foreach (var day in plan.Days.OrderBy(x => x.Order))
                    column.Item().Element(container => WorkoutDay(container, day, colors, language));
            });
            page.Footer().Element(container => Footer(container, brand.Name, language));
        })).GeneratePdf();
    }

    private static void ConfigurePage(PageDescriptor page, PlanPdfLanguage language)
    {
        page.Direction(language);
        page.Size(PageSizes.A4); page.Margin(28); page.PageColor(Colors.White);
        page.DefaultTextStyle(style => style.FontFamily(FontFamily).FontSize(9).FontColor(Ink));
    }

    private static void Header(
        IContainer container, string planName, string type, PdfClientInfo? client, string brandName, PdfColors colors,
        PlanPdfLanguage language)
    {
        container.Column(column =>
        {
            column.Item().Height(5).Background(colors.Fill);
            column.Item().PaddingTop(14).Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Text(brandName).FontSize(18).Bold().FontColor(colors.Text).DirectionAuto(language);
                    left.Item().Text(type).FontSize(9).FontColor(Muted).DirectionAuto(language);
                });
                row.RelativeItem(2).AlignEnd(language).Column(right =>
                {
                    right.Item().AlignEnd(language).Text(planName).FontSize(17).Bold().FontColor(Ink)
                        .DirectionAuto(language);
                    if (client is not null)
                        right.Item().AlignEnd(language).Text(client.Name)
                            .FontSize(8).FontColor(Muted).DirectionAuto(language);
                });
            });
            column.Item().PaddingTop(10).LineHorizontal(1).LineColor(Border);
        });
    }

    /// <summary>One day's figures. With several variants a sum would describe no day at all, so each shows its own.</summary>
    private static void DietSummary(IContainer container, DietPlanVariantResponse variant, PdfColors colors, PlanPdfLanguage language)
    {
        container.Background(colors.Tint).Border(1).BorderColor(colors.TintBorder).CornerRadius(8).Padding(12).Row(row =>
        {
            Metric(row, T(language, "Calories", "السعرات"), Whole(variant.Totals.Calories), colors, language);
            Metric(row, T(language, "Protein", "البروتين"), Whole(variant.Totals.Protein) + Grams(language), colors, language);
            Metric(row, T(language, "Carbs", "الكربوهيدرات"), Whole(variant.Totals.Carbohydrates) + Grams(language), colors, language);
            Metric(row, T(language, "Fat", "الدهون"), Whole(variant.Totals.Fat) + Grams(language), colors, language);
        });
    }

    private static void WorkoutSummary(IContainer container, WorkoutPlanResponse plan, PdfColors colors, PlanPdfLanguage language)
    {
        var exerciseCount = plan.Days.Sum(x => x.Exercises.Count);
        container.Background(colors.Tint).Border(1).BorderColor(colors.TintBorder).CornerRadius(8).Padding(12).Row(row =>
        {
            Metric(row, T(language, "Workout days", "أيام التدريب"), plan.Days.Count.ToString(CultureInfo.InvariantCulture), colors, language);
            Metric(row, T(language, "Exercises", "التمارين"), exerciseCount.ToString(CultureInfo.InvariantCulture), colors, language);
            Metric(row, T(language, "Created", "تاريخ الإنشاء"), plan.CreatedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), colors, language);
        });
    }

    private static void Metric(RowDescriptor row, string label, string value, PdfColors colors, PlanPdfLanguage language)
    {
        row.RelativeItem().AlignCenter().Column(column =>
        {
            column.Item().AlignCenter().Text(value).FontSize(13).Bold().FontColor(colors.Text).DirectionAuto(language);
            column.Item().AlignCenter().Text(label).FontSize(7).FontColor(Muted).DirectionAuto(language);
        });
    }

    private static void ActiveNotes(ColumnDescriptor column, IEnumerable<string> notes, PdfColors colors, PlanPdfLanguage language)
    {
        var values = notes.ToArray();
        if (values.Length == 0) return;
        column.Item().Border(1).BorderColor(Border).CornerRadius(8).Padding(10).Column(noteColumn =>
        {
            noteColumn.Spacing(4);
            noteColumn.Item().Text(T(language, "Coach notes", "ملاحظات المدرب")).Bold().FontColor(colors.Text).DirectionAuto(language);
            foreach (var note in values)
                noteColumn.Item().Text("• " + note).FontColor(Ink).DirectionAuto(language);
        });
    }

    private static void DietVariant(IContainer container, DietPlanVariantResponse version, bool showMacros, PdfColors colors, PlanPdfLanguage language)
    {
        container.Column(column =>
        {
            column.Spacing(8);
            column.Item().Background(colors.Fill).CornerRadius(6).Padding(9).Row(row =>
            {
                row.RelativeItem().Text(PdfLanguageText.Name(version.NameEn, version.NameAr, language))
                    .Bold().FontSize(11).FontColor(colors.OnFill).DirectionAuto(language);
                row.RelativeItem().AlignEnd(language).Text(VariantFigures(version.Totals, showMacros, language))
                    .FontColor(colors.OnFill).DirectionAuto(language);
            });
            if (!string.IsNullOrWhiteSpace(version.Notes))
                column.Item().Text(version.Notes).FontColor(Muted).DirectionAuto(language);
            foreach (var meal in version.Meals.OrderBy(x => x.Order))
                column.Item().Element(mealContainer => DietMeal(mealContainer, meal,
                    version.ReplacementGroups.Where(x => x.TargetMealId == meal.Id).ToArray(), colors, language));
        });
    }

    private static string VariantFigures(NutritionTotals totals, bool showMacros, PlanPdfLanguage language)
    {
        var calories = $"{Whole(totals.Calories)} {Kcal(language)}";
        return showMacros
            ? $"{calories}  •  {T(language, "Protein", "بروتين")} {Whole(totals.Protein)}{Grams(language)}  •  " +
              $"{T(language, "Carbs", "كربوهيدرات")} {Whole(totals.Carbohydrates)}{Grams(language)}  •  {T(language, "Fat", "دهون")} {Whole(totals.Fat)}{Grams(language)}"
            : calories;
    }

    private static void DietMeal(
        IContainer container, MealResponse meal, IReadOnlyList<DietReplacementGroupResponse> replacements,
        PdfColors colors, PlanPdfLanguage language)
    {
        container.Border(1).BorderColor(Border).CornerRadius(7).Padding(9).Column(column =>
        {
            column.Spacing(6);
            column.Item().Row(row =>
            {
                row.RelativeItem().Text(PdfLanguageText.Name(meal.NameEn, meal.NameAr, language))
                    .Bold().FontSize(10).DirectionAuto(language);
                row.RelativeItem().AlignEnd(language).Text($"{Whole(meal.Totals.Calories)} {Kcal(language)}")
                    .FontColor(colors.Text).DirectionAuto(language);
            });
            if (!string.IsNullOrWhiteSpace(meal.Notes))
                column.Item().Text(meal.Notes).FontSize(8).FontColor(Muted).DirectionAuto(language);
            if (meal.Options.Count == 0 && meal.FoodItems.Count > 0)
                column.Item().Table(table => DietFoodTable(table, meal.FoodItems, language));
            // A flexible meal (§13) lists each option; the client eats one of them.
            foreach (var option in meal.Options.OrderBy(x => x.Order))
            {
                column.Item().Text($"{PdfLanguageText.Name(option.NameEn, option.NameAr, language)} - {Whole(option.Totals.Calories)} {Kcal(language)}")
                    .Bold().FontSize(9).FontColor(colors.Text).DirectionAuto(language);
                column.Item().Table(table => DietFoodTable(table,
                    meal.FoodItems.Where(x => x.MealOptionId == option.Id).ToArray(), language));
            }
            foreach (var group in replacements.OrderBy(x => x.Order))
                column.Item().Background("#F9FAFB").Padding(7).Column(alternatives =>
                {
                    alternatives.Item().Text(group.Title).Bold().FontSize(8).FontColor(Muted).DirectionAuto(language);
                    foreach (var option in group.Options.OrderBy(x => x.Order))
                    {
                        var label = option.ReplacementFoodItemId.HasValue
                            ? T(language, "Food alternative", "بديل غذائي")
                            : T(language, "Meal alternative", "وجبة بديلة");
                        var name = PdfLanguageText.Name(option.ReplacementNameEn, option.ReplacementNameAr, language);
                        var amount = option.EffectiveQuantity is { } quantity
                            ? $" {Number(quantity)} {(language == PlanPdfLanguage.Arabic ? option.UnitLabelAr : option.UnitLabel)}"
                            : string.Empty;
                        alternatives.Item().Text($"• {label}: {name}{amount} - {Whole(option.Totals.Calories)} {Kcal(language)}")
                            .FontSize(8).DirectionAuto(language);
                    }
                });
        });
    }

    private static void DietFoodTable(TableDescriptor table, IReadOnlyList<MealFoodItemResponse> rows, PlanPdfLanguage language)
    {
        var showNotes = PdfColumnVisibility.DietNotes(rows);
        table.ColumnsDefinition(columns =>
        {
            columns.RelativeColumn(3); columns.RelativeColumn(); columns.RelativeColumn();
            columns.RelativeColumn(); columns.RelativeColumn(); columns.RelativeColumn();
            if (showNotes) columns.RelativeColumn(2);
        });
        table.Header(header =>
        {
            HeaderCell(header, T(language, "Food", "الصنف"), language);
            HeaderCell(header, T(language, "Qty", "الكمية"), language);
            HeaderCell(header, T(language, "Calories", "السعرات"), language);
            HeaderCell(header, T(language, "Protein", "البروتين"), language);
            HeaderCell(header, T(language, "Carbs", "الكربوهيدرات"), language);
            HeaderCell(header, T(language, "Fat", "الدهون"), language);
            if (showNotes) HeaderCell(header, T(language, "Notes", "ملاحظات"), language);
        });
        foreach (var row in rows.OrderBy(x => x.Order))
        {
            BodyCell(table, PdfLanguageText.Name(row.FoodNameEn, row.FoodNameAr, language), language);
            BodyCell(table, $"{Number(row.Quantity)} {(language == PlanPdfLanguage.Arabic ? row.UnitLabelAr : row.UnitLabel)}", language);
            BodyCell(table, Whole(row.Totals.Calories), language);
            BodyCell(table, Whole(row.Totals.Protein), language);
            BodyCell(table, Whole(row.Totals.Carbohydrates), language);
            BodyCell(table, Whole(row.Totals.Fat), language);
            if (showNotes) BodyCell(table, row.Notes ?? string.Empty, language);
        }
    }

    private static void WorkoutDay(IContainer container, WorkoutDayResponse day, PdfColors colors, PlanPdfLanguage language)
    {
        container.Border(1).BorderColor(Border).CornerRadius(7).Padding(9).Column(column =>
        {
            column.Spacing(6);
            column.Item().Background(colors.Fill).CornerRadius(5).Padding(8).Row(row =>
            {
                row.RelativeItem().Text(PdfLanguageText.Name(day.NameEn, day.NameAr, language))
                    .Bold().FontSize(11).FontColor(colors.OnFill).DirectionAuto(language);
                if (!string.IsNullOrWhiteSpace(day.Subtitle))
                    row.RelativeItem().AlignEnd(language).Text(day.Subtitle).FontColor(colors.OnFill).DirectionAuto(language);
            });
            if (!string.IsNullOrWhiteSpace(day.Notes))
                column.Item().Text(day.Notes).FontSize(8).FontColor(Muted).DirectionAuto(language);
            if (day.Exercises.Count == 0)
                column.Item().Element(empty => Empty(empty, T(language, "No exercises prescribed.", "لا توجد تمارين محددة."), language));
            else column.Item().Table(table => WorkoutTable(table, day.Exercises, colors, language));
        });
    }

    private static void WorkoutTable(TableDescriptor table, IReadOnlyList<WorkoutExerciseResponse> rows, PdfColors colors, PlanPdfLanguage language)
    {
        var visible = PdfColumnVisibility.Workout(rows);
        table.ColumnsDefinition(columns =>
        {
            columns.RelativeColumn(3);
            if (visible.Sets) columns.RelativeColumn(); if (visible.Reps) columns.RelativeColumn();
            if (visible.Load) columns.RelativeColumn(); if (visible.Effort) columns.RelativeColumn();
            if (visible.Tempo) columns.RelativeColumn(); if (visible.Rest) columns.RelativeColumn();
            if (visible.Notes) columns.RelativeColumn(2);
            if (visible.Video) columns.RelativeColumn();
        });
        table.Header(header =>
        {
            HeaderCell(header, T(language, "Exercise", "التمرين"), language);
            if (visible.Sets) HeaderCell(header, T(language, "Sets", "المجموعات"), language);
            if (visible.Reps) HeaderCell(header, T(language, "Reps", "التكرارات"), language);
            if (visible.Load) HeaderCell(header, T(language, "Load", "الوزن"), language);
            if (visible.Effort) HeaderCell(header, "RIR / RPE", language);
            if (visible.Tempo) HeaderCell(header, T(language, "Tempo", "الإيقاع"), language);
            if (visible.Rest) HeaderCell(header, T(language, "Rest", "الراحة"), language);
            if (visible.Notes) HeaderCell(header, T(language, "Notes", "ملاحظات"), language);
            if (visible.Video) HeaderCell(header, T(language, "Video", "فيديو"), language);
        });
        foreach (var row in rows.OrderBy(x => x.Order))
        {
            var summary = PrescriptionSummary.Of(row.Sets, language == PlanPdfLanguage.Arabic);
            // A grouped exercise shows its label (A1, A2) and every block but the main one its name.
            var block = row.Block switch
            {
                WorkoutBlock.WarmUp => T(language, "Warm-up", "إحماء") + " · ",
                WorkoutBlock.Cooldown => T(language, "Cool-down", "تهدئة") + " · ",
                _ => string.Empty
            };
            var label = row.GroupLabel is null ? string.Empty : row.GroupLabel + " ";
            BodyCell(table, block + label + PdfLanguageText.Name(row.ExerciseNameEn, row.ExerciseNameAr, language), language);
            if (visible.Sets) BodyCell(table, summary.Sets, language);
            if (visible.Reps) BodyCell(table, PdfLayout.Figure(summary.Reps, language), language);
            if (visible.Load) BodyCell(table, summary.Load, language);
            if (visible.Effort) BodyCell(table, summary.Effort, language);
            if (visible.Tempo) BodyCell(table, summary.Tempo, language);
            if (visible.Rest) BodyCell(table, summary.Rest, language);
            if (visible.Notes) BodyCell(table, row.Notes ?? string.Empty, language);
            if (visible.Video)
            {
                var cell = table.Cell().BorderBottom(1).BorderColor(Border).PaddingVertical(5).AlignCenter();
                if (!string.IsNullOrWhiteSpace(row.YouTubeUrl))
                    cell.Hyperlink(row.YouTubeUrl).Text(T(language, "Open", "فتح")).FontColor(colors.Text).Underline().DirectionAuto(language);
                else cell.Text(string.Empty);
            }
        }
    }

    /// <summary>Unit abbreviations as the glossary writes them (P20): g / جم, kcal / سعرة.</summary>
    private static string Grams(PlanPdfLanguage language) => T(language, " g", " جم");
    private static string Kcal(PlanPdfLanguage language) => T(language, "kcal", "سعرة");

    private static void HeaderCell(TableCellDescriptor cells, string text, PlanPdfLanguage language) =>
        cells.Cell().Background("#F2F4F7").BorderBottom(1).BorderColor(Border).Padding(5)
            .Text(text).Bold().FontSize(7).FontColor("#344054").DirectionAuto(language);
    private static void BodyCell(TableDescriptor table, string text, PlanPdfLanguage language) =>
        table.Cell().BorderBottom(1).BorderColor(Border).PaddingVertical(5).PaddingHorizontal(3)
            .Text(text).FontSize(7).DirectionAuto(language);

    private static void Empty(IContainer container, string text, PlanPdfLanguage language) =>
        container.Background("#F9FAFB").Padding(9).AlignCenter().Text(text).FontColor(Muted).DirectionAuto(language);

    private static void Footer(IContainer container, string brandName, PlanPdfLanguage language)
    {
        container.PaddingTop(8).BorderTop(1).BorderColor(Border).Row(row =>
        {
            row.RelativeItem().Text(brandName).FontSize(7).FontColor(Muted).DirectionAuto(language);
            var pageNumber = row.RelativeItem().AlignEnd(language)
                .DefaultTextStyle(style => style.FontSize(7).FontColor(Muted));
            pageNumber.Text(text =>
            {
                text.Span(T(language, "Page ", "صفحة ")); text.CurrentPageNumber();
                text.Span(T(language, " of ", " من ")); text.TotalPages();
            });
        });
    }

    /// <summary>"Diet plan · V2 · 2026-10-01 – 2026-12-31": the version and its program dates (D4, §4).</summary>
    private static string Kind(string type, PlanRevisionInfo revision, PlanPdfLanguage language)
    {
        var text = $"{type}  •  {T(language, "V", "الإصدار ")}{revision.VersionNumber.ToString(CultureInfo.InvariantCulture)}";
        if (revision.StartDate is null && revision.EndDate is null) return text;
        return $"{text}  •  {Date(revision.StartDate)} – {Date(revision.EndDate)}";
    }

    private static string Date(DateOnly? value) =>
        value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "…";

    /// <summary>Planned energy and nutrients read better as whole numbers; amounts to weigh keep their decimals.</summary>
    private static string Whole(decimal value) => Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    private static string T(PlanPdfLanguage language, string english, string arabic) =>
        language == PlanPdfLanguage.Arabic ? arabic : english;
}

/// <summary>The QuestPDF licence and the embedded Noto Sans Arabic font, set up once for every renderer.</summary>
internal static class PdfFonts
{
    public const string Family = "Noto Sans Arabic";
    private static readonly object Lock = new();
    private static bool _initialized;

    public static void Ensure()
    {
        lock (Lock)
        {
            if (_initialized) return;
            QuestPDF.Settings.License = LicenseType.Community;
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(
                "CoachHub.Infrastructure.Pdf.Fonts.NotoSansArabic.ttf")
                ?? throw new InvalidOperationException("Embedded PDF font was not found.");
            FontManager.RegisterFont(stream);
            _initialized = true;
        }
    }
}
