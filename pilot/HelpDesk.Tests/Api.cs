using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace HelpDesk.Tests;

/// <summary>Short calls to the help desk endpoints.</summary>
internal static class Api
{
    public const string TicketsUrl = "/api/admin/helpdesk/tickets";

    public static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static async Task<Guid> CreateTicketAsync(this HttpClient client, string title, string priority = "normal")
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(TicketsUrl, new { title, description = "Text", priority }, Cancel);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("id").GetGuid();
    }

    public static Task<JsonElement> GetJsonAsync(this HttpClient client, string url) =>
        client.GetFromJsonAsync<JsonElement>(url, Cancel);

    public static Task<JsonElement> TicketAsync(this HttpClient client, Guid id) => client.GetJsonAsync($"{TicketsUrl}/{id}");

    public static async Task<HttpStatusCode> ActAsync(this HttpClient client, Guid id, string action)
    {
        using HttpResponseMessage response = await client.PostAsync(new Uri($"{TicketsUrl}/{id}/{action}", UriKind.Relative), null, Cancel);
        return response.StatusCode;
    }

    /// <summary>A 409 whose "detail" the UI shows.</summary>
    public static async Task<string> RefusedAsync(this HttpClient client, Guid id, string action)
    {
        using HttpResponseMessage response = await client.PostAsync(new Uri($"{TicketsUrl}/{id}/{action}", UriKind.Relative), null, Cancel);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("detail").GetString()!;
    }

    public static Task<HttpResponseMessage> EditAsync(this HttpClient client, Guid id, string title, string? assigneeEmail) =>
        client.PutAsJsonAsync($"{TicketsUrl}/{id}", new { title, description = "Text", priority = "normal", assigneeEmail }, Cancel);

    public static async Task<HttpStatusCode> CommentAsync(this HttpClient client, Guid id, string body)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync($"{TicketsUrl}/{id}/comments", new { body }, Cancel);
        return response.StatusCode;
    }

    public static async Task<string[]> TitlesAsync(this HttpClient client, string query) =>
        [.. (await client.GetJsonAsync($"{TicketsUrl}?{query}")).GetProperty("items").EnumerateArray()
            .Select(t => t.GetProperty("title").GetString()!)];
}
