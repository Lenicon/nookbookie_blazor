using System.Text.Json.Serialization;

namespace nookbookie.Models;

public class Book
{
    public Guid Id { get; set; }
    public Guid AuthorId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string? CoverUrl { get; set; }
    public bool IsPublished { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Embedded by PostgREST via select=*,chapters(*)</summary>
    public List<Chapter> Chapters { get; set; } = new();

    /// <summary>Filled in client-side from public.users.</summary>
    [JsonIgnore]
    public string AuthorName { get; set; } = "A cozy writer";
}

public class Chapter
{
    public Guid Id { get; set; }
    public Guid BookId { get; set; }
    public string Title { get; set; } = "";
    public int ChapterNumber { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class BookPage
{
    public Guid Id { get; set; }
    public Guid ChapterId { get; set; }
    public int PageNumber { get; set; }
    public string Content { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class ShelfItem
{
    public Guid UserId { get; set; }
    public Guid BookId { get; set; }
    public DateTimeOffset SavedAt { get; set; }
    public string? Status { get; set; }
    public Guid? LastReadPageId { get; set; }

    /// <summary>Embedded by PostgREST via select=*,books(*,chapters(*))</summary>
    [JsonPropertyName("books")]
    public Book? Book { get; set; }
}

public class UserProfile
{
    public Guid Id { get; set; }
    public string? Username { get; set; }
}
