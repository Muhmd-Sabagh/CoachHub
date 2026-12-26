using System.Globalization;
using CoachHub.Application.Adherence;
using CoachHub.Application.FitnessTests;
using CoachHub.Application.Pdf;
using CoachHub.Application.Progress;
using CoachHub.Application.Reports;
using CoachHub.Domain.CheckIns;
using CoachHub.Domain.FitnessTests;
using CoachHub.Domain.Progress;
using CoachHub.Domain.WorkoutTracking;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace CoachHub.Infrastructure.Pdf;

/// <summary>
/// The weekly and monthly client report (§44) as a PDF: the coach's brand name and colour, then body, nutrition,
/// training, tests (P20), lifestyle, adherence and check-ins for the period, in English or Arabic (right to left).
/// </summary>
public sealed class QuestReportPdfRenderer : IReportPdfRenderer
{
    private const string Ink = "#101828";
    private const string Muted = "#667085";
    private const string Border = "#E4E7EC";
    private const string Light = "#F9FAFB";

    public QuestReportPdfRenderer() => PdfFonts.Ensure();

    public byte[] Render(ClientReport report, PlanPdfLanguage language)
    {
        var colors = PdfColors.Of(report.BrandColor);
        var brand = colors.Text;
        var p = report.Progress;
        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(28);
            page.PageColor(Colors.White);
            page.Direction(language);
            page.DefaultTextStyle(style => style.FontFamily(PdfFonts.Family).FontSize(9).FontColor(Ink));
            page.Header().Column(column =>
            {
                column.Item().Height(5).Background(colors.Fill);
                column.Item().PaddingTop(12).Row(row =>
                {
                    row.RelativeItem().Column(left =>
                    {
                        left.Item().Text(report.BrandName).FontSize(16).Bold().FontColor(brand).DirectionAuto(language);
                        left.Item().Text(T(language, report.Period == ReportPeriod.Week ? "Weekly report" : "Monthly report",
                            report.Period == ReportPeriod.Week ? "التقرير الأسبوعي" : "التقرير الشهري")).FontSize(9).FontColor(Muted).DirectionAuto(language);
                    });
                    row.RelativeItem(2).AlignEnd(language).Column(right =>
                    {
                        right.Item().AlignEnd(language).Text(report.ClientName).FontSize(16).Bold().DirectionAuto(language);
                        right.Item().AlignEnd(language).Text($"{D(report.From)} – {D(report.To)}").FontSize(8).FontColor(Muted);
                    });
                });
                column.Item().PaddingTop(8).LineHorizontal(1).LineColor(Border);
            });

            page.Content().PaddingVertical(10).Column(column =>
            {
                column.Spacing(10);
                column.Item().Background(Light).Border(1).BorderColor(Border).CornerRadius(8).Padding(10).Row(row =>
                {
                    Tile(row, T(language, "Overall adherence", "الالتزام العام"), Percent(p.Adherence.OverallPercent), brand, language);
                    Tile(row, T(language, "Workouts", "التمارين"), PdfLayout.Figure($"{p.Training.Summary.CompletedSessions} / {p.Training.Summary.ScheduledSessions}", language), brand, language);
                    Tile(row, T(language, "Avg calories", "متوسط السعرات"), p.Nutrition.AverageConsumed is { } eaten ? N(eaten.Calories, 0) : "–", brand, language);
                    Tile(row, T(language, "Weight change", "تغير الوزن"), Signed(p.Body.Weight.Change, " " + T(language, "kg", "كجم"), language), brand, language);
                });

                Section(column, T(language, "Body", "الجسم"), brand, language, table =>
                {
                    Head(table, language, T(language, "Measure", "القياس"), T(language, "Start", "البداية"), T(language, "Current", "الحالي"), T(language, "Change", "التغير"));
                    Series(table, T(language, "Weight (kg)", "الوزن (كجم)"), p.Body.Weight, language);
                    Series(table, T(language, "Body fat (%)", "نسبة الدهون (%)"), p.Body.BodyFat, language);
                    foreach (var site in p.Body.Measurements.Where(x => x.Summary.Count > 0))
                        Series(table, $"{SiteName(site.Site, language)} ({T(language, "cm", "سم")})", site.Summary, language);
                });

                Section(column, T(language, "Nutrition", "التغذية"), brand, language, table =>
                {
                    Head(table, language, T(language, "", ""), T(language, "Calories", "السعرات"), T(language, "Protein", "البروتين"), T(language, "Carbs / Fat", "كربوهيدرات / دهون"));
                    Macro(table, T(language, "Average eaten", "المتوسط المتناول"), p.Nutrition.AverageConsumed, language);
                    Macro(table, T(language, "Average target", "متوسط الهدف"), p.Nutrition.AverageTarget, language);
                    Row(table, language, T(language, "Logged days", "أيام التسجيل"), PdfLayout.Figure($"{p.Nutrition.LoggedDays} / {p.Nutrition.Days}", language),
                        T(language, "Adherence", "الالتزام"), Percent(p.Nutrition.AdherencePercent));
                });

                Section(column, T(language, "Training", "التدريب"), brand, language, table =>
                {
                    Head(table, language, T(language, "Workouts", "التمارين"), T(language, "Sets", "المجموعات"), T(language, "Reps", "التكرارات"), T(language, "Volume (kg)", "الحجم (كجم)"));
                    Row(table, language, PdfLayout.Figure($"{p.Training.Summary.CompletedSessions} / {p.Training.Summary.ScheduledSessions}", language),
                        N(p.Training.Summary.Sets), N(p.Training.Summary.Reps), N(p.Training.Summary.VolumeKg, 0));
                    foreach (var record in p.Training.RecentRecords.Where(x => x.AchievedOn >= report.From && x.AchievedOn <= report.To).Take(8))
                        Row(table, language, T(language, "New record", "رقم قياسي"), PdfLanguageText.Name(record.ExerciseNameEn, record.ExerciseNameAr, language),
                            RecordName(record.Type, language), N(record.Value));
                });

                if (p.Training.Tests.Count > 0)
                    Section(column, T(language, "Tests", "الاختبارات"), brand, language, table =>
                    {
                        Head(table, language, T(language, "Test", "الاختبار"), T(language, "Latest", "الأحدث"),
                            T(language, "Change", "التغير"), T(language, "Rating", "التقييم"));
                        foreach (var test in p.Training.Tests)
                            TestRow(table, test, language);
                    });

                Section(column, T(language, "Lifestyle", "نمط الحياة"), brand, language, table =>
                {
                    Head(table, language, "", T(language, "Average", "المتوسط"), T(language, "Days on target", "أيام تحقيق الهدف"), T(language, "Target", "الهدف"));
                    var l = p.Lifestyle;
                    Row(table, language, T(language, "Steps", "الخطوات"), l.AverageSteps?.ToString(CultureInfo.InvariantCulture) ?? "–",
                        PdfLayout.Figure($"{l.StepsGoalDays} / {l.StepsDays}", language), p.Targets.Steps?.ToString(CultureInfo.InvariantCulture) ?? "–");
                    Row(table, language, T(language, "Sleep (h)", "النوم (ساعة)"), l.AverageSleepHours is { } h ? N(h) : "–",
                        PdfLayout.Figure($"{l.SleepGoalNights} / {l.SleepNights}", language), p.Targets.SleepHours is { } sleep ? N(sleep) : "–");
                    Row(table, language, T(language, "Water (ml)", "الماء (مل)"), l.AverageWaterMl?.ToString(CultureInfo.InvariantCulture) ?? "–",
                        PdfLayout.Figure($"{l.WaterGoalDays} / {l.WaterDays}", language), p.Targets.WaterMl?.ToString(CultureInfo.InvariantCulture) ?? "–");
                });

                Section(column, T(language, "Adherence", "الالتزام"), brand, language, table =>
                {
                    Head(table, language, T(language, "Area", "المجال"), T(language, "Score", "النتيجة"), T(language, "Weight", "الوزن النسبي"), "");
                    foreach (var area in p.Adherence.Areas)
                        Row(table, language, AreaName(area.Area, language), Percent(area.Percent), $"{area.Weight}%", "");
                    Row(table, language, T(language, "Overall", "الإجمالي"), Percent(p.Adherence.OverallPercent), "", "");
                });

                Section(column, T(language, "Check-ins", "المتابعات"), brand, language, table =>
                {
                    Head(table, language, T(language, "Due", "الموعد"), T(language, "Sent", "أُرسلت"), T(language, "Status", "الحالة"), T(language, "Replies", "الردود"));
                    foreach (var checkIn in report.CheckIns)
                        Row(table, language, D(checkIn.DueOn), checkIn.SubmittedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) +
                            (checkIn.IsLate ? T(language, " (late)", " (متأخرة)") : ""), StatusName(checkIn.Status, language), N(checkIn.Replies));
                    var adherence = p.CheckIn.Adherence;
                    Row(table, language, T(language, "Done", "المنجزة"), PdfLayout.Figure($"{adherence.Completed} / {adherence.Due}", language), Percent(adherence.Percent), "");
                    if (p.CheckIn.LatestFeedback is { } feedback)
                        Row(table, language, T(language, "Latest feedback", "آخر ملاحظة"), feedback.Text, "", "");
                });
            });

            page.Footer().PaddingTop(6).BorderTop(1).BorderColor(Border).Row(row =>
            {
                row.RelativeItem().Text($"{report.BrandName}  •  {T(language, "Generated", "أُنشئ")} {report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC")
                    .FontSize(7).FontColor(Muted).DirectionAuto(language);
                row.RelativeItem().AlignEnd(language).DefaultTextStyle(style => style.FontSize(7).FontColor(Muted)).Text(text =>
                {
                    text.Span(T(language, "Page ", "صفحة ")); text.CurrentPageNumber();
                    text.Span(T(language, " of ", " من ")); text.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    private static void Tile(RowDescriptor row, string label, string value, string brand, PlanPdfLanguage language) =>
        row.RelativeItem().AlignCenter().Column(column =>
        {
            column.Item().AlignCenter().Text(value).FontSize(13).Bold().FontColor(brand).DirectionAuto(language);
            column.Item().AlignCenter().Text(label).FontSize(7).FontColor(Muted).DirectionAuto(language);
        });

    private static void Section(ColumnDescriptor column, string title, string brand, PlanPdfLanguage language, Action<TableDescriptor> rows) =>
        column.Item().Column(section =>
        {
            section.Item().PaddingBottom(4).Text(title).FontSize(11).Bold().FontColor(brand).DirectionAuto(language);
            section.Item().Table(table =>
            {
                table.ColumnsDefinition(columns => { columns.RelativeColumn(2); columns.RelativeColumn(); columns.RelativeColumn(); columns.RelativeColumn(); });
                rows(table);
            });
        });

    private static void Head(TableDescriptor table, PlanPdfLanguage language, params string[] cells)
    {
        foreach (var cell in cells)
            table.Cell().Background(Light).BorderBottom(1).BorderColor(Border).Padding(4).Text(cell).FontSize(7.5f).Bold().FontColor(Muted).DirectionAuto(language);
    }

    private static void Row(TableDescriptor table, PlanPdfLanguage language, params string[] cells)
    {
        foreach (var cell in cells)
            table.Cell().BorderBottom(1).BorderColor(Border).Padding(4).Text(cell).DirectionAuto(language);
    }

    private static void Series(TableDescriptor table, string label, SeriesSummary summary, PlanPdfLanguage language) =>
        Row(table, language, label, summary.Start is { } start ? N(start.Value) : "–", summary.Current is { } current ? N(current.Value) : "–", Signed(summary.Change, "", language));

    private static void Macro(TableDescriptor table, string label, Application.FoodTracking.MacroAmounts? macros, PlanPdfLanguage language) =>
        Row(table, language, label, macros is null ? "–" : N(macros.Calories, 0), macros is null ? "–" : N(macros.Protein, 0) + " " + T(language, "g", "جم"),
            macros is null ? "–" : $"{N(macros.Carbohydrates, 0)} / {N(macros.Fat, 0)} {T(language, "g", "جم")}");

    /// <summary>A test's latest result with its date, the change from the previous one, and its classification.</summary>
    private static void TestRow(TableDescriptor table, TestSummaryResponse test, PlanPdfLanguage language)
    {
        var unit = UnitText(test.Unit, language);
        var latest = test.Progress.Current is { } current ? $"{N(current.Value)} {unit} ({D(current.Date)})" : "–";
        Row(table, language, PdfLanguageText.Name(test.NameEn, test.NameAr, language), latest,
            Signed(test.Progress.ChangeFromPrevious, " " + unit, language), ClassificationText(test.Classification, language));
    }

    private static string UnitText(TestUnit unit, PlanPdfLanguage language) => unit switch
    {
        TestUnit.Kilograms => T(language, "kg", "كجم"),
        TestUnit.Repetitions => T(language, "reps", "تكرار"),
        TestUnit.Seconds => T(language, "s", "ث"),
        TestUnit.Meters => T(language, "m", "م"),
        TestUnit.Centimeters => T(language, "cm", "سم"),
        TestUnit.Degrees => "°",
        TestUnit.Points => T(language, "pts", "نقطة"),
        TestUnit.BeatsPerMinute => T(language, "bpm", "نبضة/د"),
        _ => unit.ToString()
    };

    private static string ClassificationText(TestClassification? classification, PlanPdfLanguage language) => classification switch
    {
        TestClassification.Good => T(language, "Good", "جيد"),
        TestClassification.NeedsImprovement => T(language, "Needs improvement", "يحتاج إلى تحسين"),
        TestClassification.Poor => T(language, "Poor", "ضعيف"),
        _ => "–"
    };

    private static string SiteName(MeasurementSite site, PlanPdfLanguage language) => site switch
    {
        MeasurementSite.Waist => T(language, "Waist", "الخصر"),
        MeasurementSite.Chest => T(language, "Chest", "الصدر"),
        MeasurementSite.Arm => T(language, "Arm", "الذراع"),
        MeasurementSite.Thigh => T(language, "Thigh", "الفخذ"),
        MeasurementSite.Hip => T(language, "Hip", "الورك"),
        MeasurementSite.Neck => T(language, "Neck", "الرقبة"),
        MeasurementSite.Calf => T(language, "Calf", "بطة الساق"),
        _ => site.ToString()
    };

    private static string RecordName(PersonalRecordType type, PlanPdfLanguage language) => type switch
    {
        PersonalRecordType.Weight => T(language, "Heaviest weight", "أثقل وزن"),
        PersonalRecordType.Reps => T(language, "Most reps", "أكثر تكرارات"),
        PersonalRecordType.Volume => T(language, "Most volume", "أكبر حجم"),
        PersonalRecordType.EstimatedOneRepMax => T(language, "Estimated 1RM", "الحد الأقصى المقدّر (1RM)"),
        _ => type.ToString()
    };

    private static string StatusName(CheckInStatus status, PlanPdfLanguage language) => status switch
    {
        CheckInStatus.AwaitingReview => T(language, "Awaiting review", "بانتظار المراجعة"),
        CheckInStatus.Approved => T(language, "Approved", "تمت الموافقة"),
        CheckInStatus.ChangesRequested => T(language, "Changes requested", "مطلوب تعديلات"),
        _ => status.ToString()
    };

    private static string AreaName(AdherenceArea area, PlanPdfLanguage language) => area switch
    {
        AdherenceArea.Nutrition => T(language, "Nutrition", "التغذية"),
        AdherenceArea.Workout => T(language, "Workout", "التمرين"),
        AdherenceArea.CheckIn => T(language, "Check-in", "المتابعة"),
        AdherenceArea.Steps => T(language, "Steps", "الخطوات"),
        AdherenceArea.Water => T(language, "Water", "الماء"),
        AdherenceArea.Sleep => T(language, "Sleep", "النوم"),
        _ => area.ToString()
    };

    private static string Percent(decimal? value) => value is { } v ? v.ToString("0.#", CultureInfo.InvariantCulture) + "%" : "–";
    private static string N(decimal value, int decimals = 1) => Math.Round(value, decimals).ToString("0.##", CultureInfo.InvariantCulture);
    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Signed(decimal? value, string unit, PlanPdfLanguage language) =>
        value is { } v ? PdfLayout.Figure((v > 0 ? "+" : "") + Math.Round(v, 1).ToString("0.#", CultureInfo.InvariantCulture), language) + unit : "–";
    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string T(PlanPdfLanguage language, string english, string arabic) => language == PlanPdfLanguage.Arabic ? arabic : english;
}
