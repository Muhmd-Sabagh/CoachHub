using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using CoachHub.Application.DietPlanning;
using CoachHub.Application.Nutrition;
using CoachHub.Application.ReferenceData;
using CoachHub.Application.Settings;
using CoachHub.Application.Training;
using CoachHub.Application.WorkoutPlanning;
using CoachHub.Domain.Nutrition;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.WorkoutPlanning;

namespace CoachHub.IntegrationTests.Pdf;

public sealed partial class PlanPdfEndpointTests : IClassFixture<CoachHubApiFactory>
{
    private readonly CoachHubApiFactory _factory;
    private readonly HttpClient _client;
    private readonly HttpClient _admin;
    public PlanPdfEndpointTests(CoachHubApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new() { AllowAutoRedirect = false });
        _admin = factory.CreateAdminClient();
    }

    [Fact]
    public async Task Preview_and_download_generate_english_and_arabic_pdfs_without_server_files()
    {
        await AuthenticateAsync();
        var foodCategory = await AdminPostAsync<BilingualReferenceResponse>("/api/v1/reference-data/food-categories",
            new BilingualReferenceInput("PDF food " + Guid.NewGuid().ToString("N"), null));
        var food = await AdminPostAsync<FoodResponse>("/api/v1/nutrition/foods",
            new FoodInput("Oats", "شوفان", foodCategory.Id, FoodBaseUnit.Gram, 389, 16.9m, 66.3m, 6.9m, null));
        var exerciseCategory = await AdminPostAsync<BilingualReferenceResponse>("/api/v1/reference-data/exercise-categories",
            new BilingualReferenceInput("PDF exercise " + Guid.NewGuid().ToString("N"), null));
        var press = await AdminPostAsync<ExerciseResponse>("/api/v1/training/exercises",
            new ExerciseInput("Bench Press", "ضغط الصدر", exerciseCategory.Id, null, "https://youtu.be/example", true, PrimaryMuscleGroupId: TestWorkouts.Chest));

        var mealId = Guid.NewGuid();
        var diet = await PostAsync<DietPlanResponse>("/api/v1/diet-plans", new DietPlanInput(
            "Performance Diet", "خطة الأداء", null,
            [new(Guid.NewGuid(), "Visible coach note", 0, true), new(Guid.NewGuid(), "Hidden coach note", 1, false)],
            [
                new(Guid.NewGuid(), "Training day", "يوم التدريب", 0, true, "Active version note",
                    [new(mealId, "Breakfast", "الإفطار", 0, "Before training",
                        [new(Guid.NewGuid(), food.Id, 125, 0, "Slow release")])], []),
                new(Guid.NewGuid(), "Hidden version", "نسخة مخفية", 1, false, null,
                    [new(Guid.NewGuid(), "Hidden meal", null, 0, null, [])], [])
            ]));
        var workout = await PostAsync<WorkoutPlanResponse>("/api/v1/workout-plans", new WorkoutPlanInput(
            "Strength Builder", "بناء القوة", null,
            [new(Guid.NewGuid(), "Visible workout note", 0, true), new(Guid.NewGuid(), "Hidden workout note", 1, false)],
            [new(Guid.NewGuid(), "Push Day", "يوم الدفع", "Upper body", "Warm up", 0,
                [
                    new(Guid.NewGuid(), press.Id, 0, "Controlled", TestWorkouts.Sets(3, 8, 12, 90)),
                    new(Guid.NewGuid(), press.Id, 1, null, TestWorkouts.Sets(1))
                ])]));

        var serverPdfFilesBefore = Directory.GetFiles(AppContext.BaseDirectory, "*.pdf", SearchOption.AllDirectories);
        var dietPreview = await _client.GetAsync($"/api/v1/diet-plans/{diet.Id}/pdf/preview?language=English");
        await AssertPdfAsync(dietPreview, "inline", "Performance-Diet-diet-plan-v1-en.pdf");
        var dietArabic = await _client.GetAsync($"/api/v1/diet-plans/{diet.Id}/pdf/download?language=Arabic");
        await AssertPdfAsync(dietArabic, "attachment", "Performance-Diet-diet-plan-v1-ar.pdf");
        var workoutPreview = await _client.GetAsync($"/api/v1/workout-plans/{workout.Id}/pdf/preview?language=English");
        await AssertPdfAsync(workoutPreview, "inline", "Strength-Builder-workout-plan-v1-en.pdf");
        var workoutArabic = await _client.GetAsync($"/api/v1/workout-plans/{workout.Id}/pdf/download?language=Arabic");
        await AssertPdfAsync(workoutArabic, "attachment", "Strength-Builder-workout-plan-v1-ar.pdf");
        Assert.Equal(serverPdfFilesBefore, Directory.GetFiles(AppContext.BaseDirectory, "*.pdf", SearchOption.AllDirectories));

        await AssertBrandedAsync(diet.Id, food.Id);

        var qaOutput = Environment.GetEnvironmentVariable("COACHHUB_PDF_QA_OUTPUT");
        if (!string.IsNullOrWhiteSpace(qaOutput))
        {
            Directory.CreateDirectory(qaOutput);
            await File.WriteAllBytesAsync(Path.Combine(qaOutput, "diet-english.pdf"), await dietPreview.Content.ReadAsByteArrayAsync());
            await File.WriteAllBytesAsync(Path.Combine(qaOutput, "diet-arabic.pdf"), await dietArabic.Content.ReadAsByteArrayAsync());
            await File.WriteAllBytesAsync(Path.Combine(qaOutput, "workout-english.pdf"), await workoutPreview.Content.ReadAsByteArrayAsync());
            await File.WriteAllBytesAsync(Path.Combine(qaOutput, "workout-arabic.pdf"), await workoutArabic.Content.ReadAsByteArrayAsync());
        }
    }

    /// <summary>
    /// The coach's brand colours the plan (D1), also one too light to read as text. Two variants with an alternative
    /// render too: the summary of a single day is left out then.
    /// </summary>
    private async Task AssertBrandedAsync(Guid dietId, Guid foodId)
    {
        var plain = await _client.GetByteArrayAsync($"/api/v1/diet-plans/{dietId}/pdf/preview?language=English");
        Assert.Contains(Rgb("#465FFF"), Drawing(plain));

        DietPlanVariantInput Variant(string nameEn, string nameAr, int order)
        {
            var (meal, row) = (Guid.NewGuid(), Guid.NewGuid());
            return new(Guid.NewGuid(), nameEn, nameAr, order, true, null,
                [new(meal, "Lunch", "الغداء", 0, null, [new(row, foodId, 125 + order, 0, null)])],
                [new(Guid.NewGuid(), meal, row, "البدائل", 0, [new(Guid.NewGuid(), foodId, null, 100, 0, null)])]);
        }
        var diet = await PostAsync<DietPlanResponse>("/api/v1/diet-plans", new DietPlanInput("Cutting", "تنشيف", null, [],
            [Variant("Training day", "يوم التدريب", 0), Variant("Rest day", "يوم الراحة", 1)]));
        foreach (var (color, file) in new[] { ("#B3261E", "brand-dark"), ("#FFD54F", "brand-light") })
        {
            (await _client.PutAsJsonAsync("/api/v1/branding/coach",
                new BrandInput("Karim Strength", color, null, null, null, null, null, null))).EnsureSuccessStatusCode();
            foreach (var language in new[] { "English", "Arabic" })
            {
                var pdf = await _client.GetByteArrayAsync($"/api/v1/diet-plans/{diet.Id}/pdf/preview?language={language}");
                Assert.Contains(Rgb(color), Drawing(pdf));
                Assert.DoesNotContain(Rgb("#465FFF"), Drawing(pdf));
                if (Environment.GetEnvironmentVariable("COACHHUB_PDF_QA_OUTPUT") is { Length: > 0 } output)
                {
                    Directory.CreateDirectory(output);
                    await File.WriteAllBytesAsync(Path.Combine(output, $"{file}-{language}.pdf"), pdf);
                }
            }
        }
    }

    /// <summary>A colour as a PDF writes it: red, green and blue from 0 to 1, to two decimals.</summary>
    private static string Rgb(string color) => string.Join(' ', new[] { 1, 3, 5 }
        .Select(start => (Math.Floor(Convert.ToInt32(color.Substring(start, 2), 16) / 255d * 100) / 100).ToString("0.00", CultureInfo.InvariantCulture)));

    /// <summary>The PDF's drawing instructions: its compressed streams, unpacked, with colours cut to two decimals.</summary>
    private static string Drawing(byte[] pdf)
    {
        var text = new StringBuilder();
        var raw = Encoding.Latin1.GetString(pdf);
        for (var at = raw.IndexOf("stream\n", StringComparison.Ordinal); at >= 0; at = raw.IndexOf("stream\n", at + 1, StringComparison.Ordinal))
        {
            if (raw.AsSpan(0, at).EndsWith("end")) continue;
            try
            {
                using var unpacked = new ZLibStream(new MemoryStream(pdf, at + 7, pdf.Length - at - 7), CompressionMode.Decompress);
                using var reader = new StreamReader(unpacked, Encoding.Latin1);
                text.Append(reader.ReadToEnd());
            }
            catch (InvalidDataException)
            {
                // Not a compressed stream.
            }
        }
        return ColorInstruction().Replace(text.ToString(), match => string.Join(' ', match.Groups.Cast<Group>().Skip(1)
            .Select(part => (Math.Floor(double.Parse(part.Value, CultureInfo.InvariantCulture) * 100 + 0.0001) / 100).ToString("0.00", CultureInfo.InvariantCulture))));
    }

    [GeneratedRegex(@"(?<![\d.])(\d*\.?\d+) (\d*\.?\d+) (\d*\.?\d+)(?= rg)")]
    private static partial Regex ColorInstruction();

    [Fact]
    public async Task A_plan_with_an_Arabic_name_can_be_previewed()
    {
        await AuthenticateAsync();
        // The name the app gives a copy when it runs in Arabic.
        const string name = "Upper lower four days a week (نسخة)";
        var diet = await PostAsync<DietPlanResponse>("/api/v1/diet-plans", new DietPlanInput(name, null, null, [],
            [new(Guid.NewGuid(), "Day", null, 0, true, null, [new(Guid.NewGuid(), "Lunch", null, 0, null, [])], [])]));
        var workout = await PostAsync<WorkoutPlanResponse>("/api/v1/workout-plans",
            new WorkoutPlanInput(name, null, null, [], [new(Guid.NewGuid(), "Rest", null, null, null, 0, [])]));

        foreach (var (kind, id) in new[] { ("diet", diet.Id), ("workout", workout.Id) })
        {
            var response = await _client.GetAsync($"/api/v1/{kind}-plans/{id}/pdf/preview?language=Arabic");
            // The web server refuses a header with a line break or a letter outside ASCII; this test server doesn't.
            var header = Assert.Single(response.Content.Headers.NonValidated["Content-Disposition"]);
            Assert.All(header, character => Assert.InRange(character, ' ', '~'));
            await AssertPdfAsync(response, "inline", "نسخة");
        }
    }

    [Fact]
    public async Task Pdf_endpoints_reject_anonymous_access() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.GetAsync($"/api/v1/diet-plans/{Guid.NewGuid()}/pdf/preview")).StatusCode);

    private static async Task AssertPdfAsync(HttpResponseMessage response, string disposition, string fileName)
    {
        response.EnsureSuccessStatusCode();
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(disposition, response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains(fileName, response.Content.Headers.ContentDisposition?.FileNameStar ??
            response.Content.Headers.ContentDisposition?.FileName ?? string.Empty);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 1_000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }

    private System.Net.Http.Headers.AuthenticationHeaderValue? _coachAuthorization;

    /// <summary>
    /// Signs in as this test's coach (created on first use): tenant data is created in that
    /// coach's workspace, isolated from every other test.
    /// </summary>
    private async Task AuthenticateAsync()
    {
        _coachAuthorization ??= (await _factory.CreateCoachClientAsync()).DefaultRequestHeaders.Authorization;
        _client.DefaultRequestHeaders.Authorization = _coachAuthorization;
    }

    private async Task<T> PostAsync<T>(string uri, object input)
    {
        var response = await _client.PostAsJsonAsync(uri, input); response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Platform catalog setup (foods, exercises, categories) is administrator work.</summary>
    private async Task<T> AdminPostAsync<T>(string uri, object input)
    {
        var response = await _admin.PostAsJsonAsync(uri, input); response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
