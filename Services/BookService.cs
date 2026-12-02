using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using nookbookie.Models;

namespace nookbookie.Services;

/// <summary>Everything that talks to the Supabase tables (PostgREST).</summary>
public sealed class BookService
{
    private const string BookSelect = "select=*,chapters(*)";

    private readonly HttpClient _http;
    private readonly AuthService _auth;
    private readonly SupabaseConfig _cfg;

    public BookService(SupabaseConfig cfg, AuthService auth)
    {
        _cfg = cfg;
        _auth = auth;
        _http = new HttpClient { BaseAddress = cfg.BaseUri };
        _auth.Changed += () =>
        {
            if (!_auth.IsSignedIn) SavedBookIds = new HashSet<Guid>();
        };
    }

    /// <summary>Ids of the books the signed-in user has starred.</summary>
    public HashSet<Guid> SavedBookIds { get; private set; } = new();

    // ================================================================ reading

    public async Task<List<Book>> GetPublishedBooksAsync()
    {
        var books = await GetAsync<List<Book>>(
            $"rest/v1/books?is_published=eq.true&{BookSelect}&order=published_at.desc.nullslast");
        Normalize(books);
        await AttachAuthorsAsync(books);
        return books;
    }

    public async Task<List<Book>> GetMyBooksAsync()
    {
        var uid = RequireUser();
        var books = await GetAsync<List<Book>>(
            $"rest/v1/books?author_id=eq.{uid}&{BookSelect}&order=updated_at.desc");
        Normalize(books);
        foreach (var b in books) b.AuthorName = _auth.DisplayName;
        return books;
    }

    public async Task<Book?> GetBookAsync(Guid id)
    {
        var books = await GetAsync<List<Book>>($"rest/v1/books?id=eq.{id}&{BookSelect}");
        Normalize(books);
        await AttachAuthorsAsync(books);
        return books.FirstOrDefault();
    }

    public async Task<List<BookPage>> GetPagesAsync(Guid chapterId) =>
        await GetAsync<List<BookPage>>($"rest/v1/pages?chapter_id=eq.{chapterId}&order=page_number.asc");

    // ================================================================ my shelf (stars)

    public async Task<List<Book>> GetShelfBooksAsync()
    {
        var uid = RequireUser();
        var items = await GetAsync<List<ShelfItem>>(
            $"rest/v1/shelf_items?user_id=eq.{uid}&select=*,books(*,chapters(*))&order=saved_at.desc");

        var books = items.Where(i => i.Book is not null).Select(i => i.Book!).ToList();
        Normalize(books);
        await AttachAuthorsAsync(books);

        SavedBookIds = items.Select(i => i.BookId).ToHashSet();
        return books;
    }

    public async Task RefreshSavedAsync()
    {
        if (_auth.UserId is not Guid uid)
        {
            SavedBookIds = new HashSet<Guid>();
            return;
        }
        var items = await GetAsync<List<ShelfItem>>($"rest/v1/shelf_items?user_id=eq.{uid}&select=book_id");
        SavedBookIds = items.Select(i => i.BookId).ToHashSet();
    }

    /// <summary>Stars / un-stars a book. Returns true when the book is now saved.</summary>
    public async Task<bool> ToggleSavedAsync(Guid bookId)
    {
        var uid = RequireUser();

        if (SavedBookIds.Contains(bookId))
        {
            await SendAsync(HttpMethod.Delete, $"rest/v1/shelf_items?user_id=eq.{uid}&book_id=eq.{bookId}");
            SavedBookIds.Remove(bookId);
            return false;
        }

        await SendAsync(HttpMethod.Post, "rest/v1/shelf_items?on_conflict=user_id,book_id",
            Obj(("user_id", uid), ("book_id", bookId), ("status", "saved")),
            "resolution=ignore-duplicates,return=minimal");
        SavedBookIds.Add(bookId);
        return true;
    }

    public async Task<BookPage?> GetLastReadPageAsync(Guid bookId)
    {
        if (_auth.UserId is not Guid uid) return null;
        var items = await GetAsync<List<ShelfItem>>(
            $"rest/v1/shelf_items?user_id=eq.{uid}&book_id=eq.{bookId}&select=*");
        if (items.FirstOrDefault()?.LastReadPageId is not Guid pageId) return null;

        var pages = await GetAsync<List<BookPage>>($"rest/v1/pages?id=eq.{pageId}&select=*");
        return pages.FirstOrDefault();
    }

    public async Task SaveProgressAsync(Guid bookId, Guid pageId)
    {
        if (_auth.UserId is not Guid uid || !SavedBookIds.Contains(bookId)) return;
        await SendAsync(HttpMethod.Patch, $"rest/v1/shelf_items?user_id=eq.{uid}&book_id=eq.{bookId}",
            Obj(("last_read_page_id", pageId), ("status", "reading")), "return=minimal");
    }

    // ================================================================ profile

    /// <summary>Makes sure there is a public.users row (the SQL trigger normally does this).</summary>
    public async Task EnsureProfileAsync(string? username)
    {
        if (_auth.UserId is not Guid uid) return;
        try
        {
            await SendAsync(HttpMethod.Post, "rest/v1/users?on_conflict=id",
                Obj(("id", uid), ("username", string.IsNullOrWhiteSpace(username) ? _auth.DisplayName : username)),
                "resolution=ignore-duplicates,return=minimal");
        }
        catch { /* not fatal */ }
    }

    // ================================================================ writing: books

    public async Task<Book> CreateBookAsync(string title, string description, string? coverUrl)
    {
        var uid = RequireUser();
        var book = await PostReturnAsync<Book>("rest/v1/books", Obj(
            ("author_id", uid),
            ("title", title.Trim()),
            ("description", description.Trim()),
            ("cover_url", NullIfBlank(coverUrl))));
        book.AuthorName = _auth.DisplayName;
        return book;
    }

    public Task UpdateBookAsync(Guid id, string title, string description, string? coverUrl) =>
        SendAsync(HttpMethod.Patch, $"rest/v1/books?id=eq.{id}", Obj(
            ("title", title.Trim()),
            ("description", description.Trim()),
            ("cover_url", NullIfBlank(coverUrl)),
            ("updated_at", DateTimeOffset.UtcNow)), "return=minimal");

    public Task SetPublishedAsync(Guid id, bool published)
    {
        var body = Obj(("is_published", published), ("updated_at", DateTimeOffset.UtcNow));
        if (published) body["published_at"] = DateTimeOffset.UtcNow;
        return SendAsync(HttpMethod.Patch, $"rest/v1/books?id=eq.{id}", body, "return=minimal");
    }

    public Task DeleteBookAsync(Guid id) =>
        SendAsync(HttpMethod.Delete, $"rest/v1/books?id=eq.{id}"); // chapters/pages/shelf rows cascade (see supabase/setup.sql)

    // ================================================================ writing: chapters

    public Task<Chapter> AddChapterAsync(Guid bookId, string title, int number) =>
        PostReturnAsync<Chapter>("rest/v1/chapters", Obj(
            ("book_id", bookId), ("title", title.Trim()), ("chapter_number", number)));

    public Task UpdateChapterAsync(Guid id, string title) =>
        SendAsync(HttpMethod.Patch, $"rest/v1/chapters?id=eq.{id}",
            Obj(("title", title.Trim()), ("updated_at", DateTimeOffset.UtcNow)), "return=minimal");

    public Task SetChapterNumberAsync(Guid id, int number) =>
        SendAsync(HttpMethod.Patch, $"rest/v1/chapters?id=eq.{id}",
            Obj(("chapter_number", number), ("updated_at", DateTimeOffset.UtcNow)), "return=minimal");

    public Task DeleteChapterAsync(Guid id) =>
        SendAsync(HttpMethod.Delete, $"rest/v1/chapters?id=eq.{id}");

    // ================================================================ writing: pages

    public Task<BookPage> AddPageAsync(Guid chapterId, int number, string content) =>
        PostReturnAsync<BookPage>("rest/v1/pages", Obj(
            ("chapter_id", chapterId), ("page_number", number), ("content", content)));

    public Task UpdatePageAsync(Guid id, string content) =>
        SendAsync(HttpMethod.Patch, $"rest/v1/pages?id=eq.{id}",
            Obj(("content", content), ("updated_at", DateTimeOffset.UtcNow)), "return=minimal");

    public Task SetPageNumberAsync(Guid id, int number) =>
        SendAsync(HttpMethod.Patch, $"rest/v1/pages?id=eq.{id}",
            Obj(("page_number", number), ("updated_at", DateTimeOffset.UtcNow)), "return=minimal");

    public Task DeletePageAsync(Guid id) =>
        SendAsync(HttpMethod.Delete, $"rest/v1/pages?id=eq.{id}");

    // ================================================================ plumbing

    private Guid RequireUser() =>
        _auth.UserId ?? throw new SupabaseException("Please log in first.");

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // Dictionaries (not anonymous types) so JSON serialization survives IL trimming in WebAssembly.
    private static Dictionary<string, object?> Obj(params (string Key, object? Value)[] pairs)
    {
        var d = new Dictionary<string, object?>();
        foreach (var (k, v) in pairs) d[k] = v;
        return d;
    }

    private static void Normalize(IEnumerable<Book> books)
    {
        foreach (var b in books)
            b.Chapters = b.Chapters.OrderBy(c => c.ChapterNumber).ToList();
    }

    private async Task AttachAuthorsAsync(IEnumerable<Book> books)
    {
        var list = books.ToList();
        var ids = list.Select(b => b.AuthorId).Distinct().ToList();
        if (ids.Count == 0) return;

        try
        {
            var users = await GetAsync<List<UserProfile>>(
                $"rest/v1/users?select=id,username&id=in.({string.Join(",", ids)})");
            var names = users.ToDictionary(u => u.Id, u => u.Username);
            foreach (var b in list)
            {
                if (names.TryGetValue(b.AuthorId, out var n) && !string.IsNullOrWhiteSpace(n))
                    b.AuthorName = n;
            }
        }
        catch
        {
            // Author names are a nicety; never block the shelf on them.
        }
    }

    private async Task<string> SendAsync(HttpMethod method, string url, object? body = null, string? prefer = null)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Add("apikey", _cfg.AnonKey);

        var token = await _auth.GetAccessTokenAsync();
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        if (prefer is not null) req.Headers.Add("Prefer", prefer);
        if (body is not null) req.Content = JsonContent.Create(body);

        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
            throw new SupabaseException(JsonDefaults.ParseError(text, res.StatusCode));
        return text;
    }

    private async Task<T> GetAsync<T>(string url)
    {
        var text = await SendAsync(HttpMethod.Get, url);
        return JsonSerializer.Deserialize<T>(text, JsonDefaults.Options)
               ?? throw new SupabaseException("Got an empty response from Supabase.");
    }

    private async Task<T> PostReturnAsync<T>(string url, object body)
    {
        var text = await SendAsync(HttpMethod.Post, url, body, "return=representation");
        var rows = JsonSerializer.Deserialize<List<T>>(text, JsonDefaults.Options);
        return rows is { Count: > 0 } ? rows[0] : throw new SupabaseException("Supabase didn't return the saved row.");
    }
}
