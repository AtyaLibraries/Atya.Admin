using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Tests;

public sealed class ListAndLinkTests
{
    [Fact]
    public void A_query_is_clamped_and_cleaned()
    {
        var query = new AdminListQuery(-3, 1000, "  bob  ", " ", "DESC");

        (query.PageNumber, query.PageSize, query.Search, query.Sort).Should().Be((1, AdminListQuery.MaxPageSize, "bob", null));
        query.Descending.Should().BeTrue();
        query.SearchPattern.Should().Be("%bob%");
    }

    [Fact]
    public async Task A_query_is_read_from_the_request()
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString("?page=3&pageSize=abc&search=a%25&sort=name&dir=asc");

        AdminListQuery query = (await AdminListQuery.BindAsync(context))!;

        (query.PageNumber, query.PageSize, query.Sort, query.Direction).Should().Be((3, AdminListQuery.DefaultPageSize, "name", "asc"));
        query.SearchPattern.Should().Be("%a\\%%");
    }

    [Fact]
    public void A_bad_sort_or_direction_is_a_validation_problem()
    {
        ValidationProblem? problem = new AdminListQuery(sort: "secret", direction: "up").Validate("name", "createdAt");

        problem!.ProblemDetails.Errors.Keys.Should().BeEquivalentTo("sort", "dir");
        new AdminListQuery(sort: "CreatedAt", direction: "desc").Validate("name", "createdAt").Should().BeNull();
        new AdminListQuery().Validate().Should().BeNull();
    }

    [Fact]
    public void A_page_of_a_query_and_its_numbers()
    {
        var query = new AdminListQuery(2, 2);

        AdminPagedResult<int> page = AdminPagedResult.Create(Enumerable.Range(1, 5).AsQueryable().ApplyPage(query).ToList(), query, 5);

        page.Items.Should().Equal(3, 4);
        (page.PageNumber, page.PageSize, page.TotalCount, page.TotalPages).Should().Be((2, 2, 5, 3));
        page.Map(i => i * 10).Items.Should().Equal(30, 40);
        AdminPagedResult.Create(Array.Empty<int>(), query, 0).TotalPages.Should().Be(0);
        Enumerable.Range(1, 5).AsQueryable().ApplyPage(new AdminListQuery(int.MaxValue, 100)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("100%_a\\b", "100\\%\\_a\\\\b")]
    [InlineData("plain", "plain")]
    public void Like_wildcards_are_escaped(string text, string escaped) => AdminSearch.EscapeLike(text).Should().Be(escaped);

    [Fact]
    public void A_link_starts_at_the_public_base_url_or_else_at_the_request()
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        accessor.HttpContext.Request.Scheme = "http";
        accessor.HttpContext.Request.Host = new HostString("localhost", 5180);

        new AdminLinks(Options.Create(new AdminOptions()), accessor).Page("/tickets/42")
            .Should().Be("http://localhost:5180/admin/tickets/42");
        new AdminLinks(Options.Create(new AdminOptions { PublicBaseUrl = "https://admin.example.com/" }), accessor).Page("/tickets?status=open")
            .Should().Be("https://admin.example.com/admin/tickets?status=open");
    }

    [Theory]
    [InlineData("tickets")]
    [InlineData("/tickets/{id}")]
    public void A_link_needs_a_filled_in_route(string route)
    {
        var links = new AdminLinks(Options.Create(new AdminOptions { PublicBaseUrl = "https://a.test" }), new HttpContextAccessor());

        links.Invoking(l => l.Page(route)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_link_outside_a_request_needs_the_public_base_url()
    {
        var links = new AdminLinks(Options.Create(new AdminOptions()), new HttpContextAccessor());

        links.Invoking(l => l.Page("/tickets")).Should().Throw<InvalidOperationException>().WithMessage("*Admin:PublicBaseUrl*");
    }
}
