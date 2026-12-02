# 📚 NOOKBOOKIE

A cozy Blazor WebAssembly bookshelf. Browse a big wooden bookcase, click a book to see its
title, author and chapters, ★ star it to keep it on **My Shelf**, read it, or write your own.

## Setup

1. **Database** – in the Supabase dashboard open *SQL Editor* and run `supabase/setup.sql`
   (cascading deletes, a signup trigger that creates your `public.users` row, and Row Level Security policies).
2. **Keys** – put your project URL and anon/publishable key in `wwwroot/appsettings.json`
   (Supabase → Project Settings → API). The anon key is safe to ship in the browser; RLS protects the data.
3. *(Optional, easier testing)* Supabase → Authentication → Providers → Email → turn off **Confirm email**.
4. Run it: `dotnet run` (http://localhost:5251)

## What's inside

| Page | Route | What it does |
|---|---|---|
| Library | `/` | The big bookcase of published books, with search. Click a spine for details. |
| My Shelf | `/shelf` | Books you've starred. |
| Reader | `/read/{bookId}[/{chapter}]` | Page-by-page reading; remembers your place for starred books. |
| Write | `/write` | Your books + create a new one. |
| Editor | `/write/{bookId}` | Edit details, chapters and pages; publish / unpublish; delete. |
| Log in | `/login` | Sign in / sign up. |

Code layout: `Models/` (table classes), `Services/` (`AuthService`, `BookService` talk to Supabase over REST),
`Components/` (`Bookshelf`, `BookModal`), `Pages/`, `Layout/`, `wwwroot/css/app.css` (all styling).
