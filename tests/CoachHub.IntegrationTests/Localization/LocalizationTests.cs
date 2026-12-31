using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoachHub.Application.Auth;
using CoachHub.Application.Auth.Login;
using CoachHub.IntegrationTests.Auth;

namespace CoachHub.IntegrationTests.Localization;

/// <summary>
/// P19: errors come back in the request's language (<c>Accept-Language</c>) with their stable codes, and sign-in
/// returns the account's saved language.
/// </summary>
public sealed class LocalizationTests(CoachHubApiFactory factory) : IClassFixture<CoachHubApiFactory>
{
    [Fact]
    public async Task Validation_errors_follow_the_request_language_and_carry_their_codes()
    {
        var coachId = await factory.CreateCoachAsync();
        var account = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, coachId);
        var input = new UpdateMyProfileInput("", "letters", "xx");

        var arabic = await ProblemAsync(await SendAsync(account.Http, HttpMethod.Put, "/api/v1/me/profile", "ar", input), HttpStatusCode.BadRequest);
        Assert.Equal("تعذّر قبول البيانات", arabic.GetProperty("title").GetString());
        Assert.Equal("اختر الإنجليزية (en) أو العربية (ar).", arabic.GetProperty("errors").GetProperty("preferredLanguage")[0].GetString());
        Assert.Equal("account.language", arabic.GetProperty("errorCodes").GetProperty("preferredLanguage")[0].GetString());
        Assert.Equal("account.phone", arabic.GetProperty("errorCodes").GetProperty("phoneNumber")[0].GetString());

        // English, or no preference, keeps the thrown text and still names the code.
        foreach (var language in new[] { "en-GB,en;q=0.9", null })
        {
            var english = await ProblemAsync(await SendAsync(account.Http, HttpMethod.Put, "/api/v1/me/profile", language, input), HttpStatusCode.BadRequest);
            Assert.Equal("Validation failed", english.GetProperty("title").GetString());
            Assert.Equal("Choose English (en) or Arabic (ar).", english.GetProperty("errors").GetProperty("preferredLanguage")[0].GetString());
            Assert.Equal("account.language", english.GetProperty("errorCodes").GetProperty("preferredLanguage")[0].GetString());
        }
    }

    [Fact]
    public async Task The_framework_s_own_validation_is_localized_too()
    {
        // Empty sign-in fields fail model validation before any of our code runs.
        var problem = await ProblemAsync(await SendAsync(factory.CreateClient(), HttpMethod.Post, "/api/v1/auth/login", "en;q=0.4, ar-EG;q=0.8", new { login = "", password = "" }), HttpStatusCode.BadRequest);
        Assert.Equal("يوجد خطأ أو أكثر في البيانات المدخلة.", problem.GetProperty("title").GetString());
        Assert.Equal("هذا الحقل مطلوب.", problem.GetProperty("errors").GetProperty("Login")[0].GetString());
        Assert.Equal("problem.fieldRequired", problem.GetProperty("errorCodes").GetProperty("Login")[0].GetString());
    }

    [Fact]
    public async Task Staff_validation_and_conflict_messages_come_back_in_Arabic()
    {
        // P21: messages only the coach or the Administrator meets are in the catalog too.
        var coach = await factory.CreateCoachClientAsync();
        var invalid = await ProblemAsync(await SendAsync(coach, HttpMethod.Post, "/api/v1/clients", "ar", new { name = "", phone = (string?)null, email = (string?)null, joinDate = (string?)null }),
            HttpStatusCode.BadRequest);
        Assert.Contains("اسم العميل مطلوب.", invalid.GetProperty("errors").EnumerateObject().SelectMany(x => x.Value.EnumerateArray()).Select(x => x.GetString()));

        var platformTest = await SendAsync(coach, HttpMethod.Delete, "/api/v1/fitness-tests/" + CoachHub.Infrastructure.FitnessTests.TestDefinitionSeed.All[0].Id, "ar");
        var forbidden = await ProblemAsync(platformTest, HttpStatusCode.Forbidden);
        Assert.Equal("يدير المسؤولون اختبارات المنصة. أنشئ اختبارًا مخصصًا بدلًا من ذلك.", forbidden.GetProperty("detail").GetString());
        Assert.Equal("staff.tests.2", forbidden.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_missing_resource_is_reported_in_Arabic_with_its_code()
    {
        var coach = await factory.CreateCoachClientAsync();
        var problem = await ProblemAsync(await SendAsync(coach, HttpMethod.Get, $"/api/v1/clients/{Guid.NewGuid()}", "ar"), HttpStatusCode.NotFound);
        Assert.Equal("غير موجود", problem.GetProperty("title").GetString());
        Assert.Equal("العنصر المطلوب غير موجود.", problem.GetProperty("detail").GetString());
        Assert.Equal("problem.notFoundDetail", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Refusals_speak_plainly()
    {
        var admin = factory.CreateAdminClient();
        async Task<JsonElement> RefusedAsync(HttpMethod method, string path, object? body, HttpStatusCode status) =>
            await ProblemAsync(await SendAsync(admin, method, path, "en", body), status);

        // A food saved without a category sends an empty text where an ID belongs.
        var food = await RefusedAsync(HttpMethod.Post, "/api/v1/nutrition/foods", new { nameEn = "Rice", foodCategoryId = "" }, HttpStatusCode.BadRequest);
        var error = Assert.Single(food.GetProperty("errors").EnumerateObject());
        Assert.Equal(("foodCategoryId", "This value is missing or not valid."), (error.Name, error.Value[0].GetString()));

        const string currencies = "/api/v1/reference-data/currencies";
        foreach (var code in new[] { "TOOLONG", "EG", "E1P" })
        {
            var refused = await RefusedAsync(HttpMethod.Post, currencies, new { code, name = "Pound" }, HttpStatusCode.BadRequest);
            Assert.Equal("Use the currency's three-letter code, such as EGP or USD.", refused.GetProperty("errors").GetProperty("code")[0].GetString());
        }
        (await SendAsync(admin, HttpMethod.Post, currencies, "en", new { code = "qzz", name = "Pound" })).EnsureSuccessStatusCode();
        var taken = await RefusedAsync(HttpMethod.Post, currencies, new { code = "QZZ", name = "Pound" }, HttpStatusCode.Conflict);
        Assert.Equal("An entry with this name or code already exists.", taken.GetProperty("detail").GetString());

        var missing = await ProblemAsync(await SendAsync(await factory.CreateCoachClientAsync(), HttpMethod.Get, $"/api/v1/clients/{Guid.NewGuid()}", "en"), HttpStatusCode.NotFound);
        Assert.Equal("Client was not found.", missing.GetProperty("detail").GetString());

        var reset = await RefusedAsync(HttpMethod.Post, "/api/v1/auth/password-reset/request", new { email = "bad" }, HttpStatusCode.BadRequest);
        Assert.Equal("A valid email address is required.", reset.GetProperty("errors").GetProperty("email")[0].GetString());
        // A well-formed address gets the same answer whether or not it has an account.
        Assert.Equal(HttpStatusCode.Accepted, (await SendAsync(admin, HttpMethod.Post, "/api/v1/auth/password-reset/request", "en", new { email = "nobody@coachhub.test" })).StatusCode);
    }

    [Fact]
    public async Task Sign_in_returns_the_saved_language()
    {
        var coachId = await factory.CreateCoachAsync();
        var account = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, coachId);
        (await account.Http.PutAsJsonAsync("/api/v1/me/profile", new UpdateMyProfileInput("Coach", null, "ar"))).EnsureSuccessStatusCode();

        var login = await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login",
            new { login = account.Email, password = TestIdentities.AccountPassword });
        login.EnsureSuccessStatusCode();
        Assert.Equal("ar", (await login.Content.ReadFromJsonAsync<LoginResult>())!.PreferredLanguage);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient http, HttpMethod method, string path, string? language, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (language is not null) request.Headers.TryAddWithoutValidation("Accept-Language", language);
        if (body is not null) request.Content = JsonContent.Create(body);
        return http.SendAsync(request);
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>())!;
    }
}
