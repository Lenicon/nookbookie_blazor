-- =====================================================================
-- nookbookie · Supabase setup
-- Run this once in: Supabase dashboard → SQL Editor → New query.
-- It is safe to run again (policies/triggers are dropped & recreated).
-- =====================================================================

-- 1) Deleting a book should also delete its chapters, pages and shelf entries.
alter table public.chapters
  drop constraint if exists chapters_book_id_fkey,
  add  constraint chapters_book_id_fkey
       foreign key (book_id) references public.books(id) on delete cascade;

alter table public.pages
  drop constraint if exists pages_chapter_id_fkey,
  add  constraint pages_chapter_id_fkey
       foreign key (chapter_id) references public.chapters(id) on delete cascade;

alter table public.shelf_items
  drop constraint if exists shelf_items_book_id_fkey,
  add  constraint shelf_items_book_id_fkey
       foreign key (book_id) references public.books(id) on delete cascade;

-- 2) Automatically create a public.users row (with username) when someone signs up.
create or replace function public.handle_new_user()
returns trigger
language plpgsql
security definer
set search_path = public
as $$
begin
  insert into public.users (id, username)
  values (
    new.id,
    coalesce(nullif(new.raw_user_meta_data->>'username', ''), split_part(new.email, '@', 1))
  )
  on conflict (id) do nothing;
  return new;
end;
$$;

drop trigger if exists on_auth_user_created on auth.users;
create trigger on_auth_user_created
  after insert on auth.users
  for each row execute function public.handle_new_user();

-- Back-fill anyone who signed up before the trigger existed.
insert into public.users (id, username)
select id, coalesce(nullif(raw_user_meta_data->>'username', ''), split_part(email, '@', 1))
from auth.users
on conflict (id) do nothing;

-- 3) Row Level Security
alter table public.users       enable row level security;
alter table public.books       enable row level security;
alter table public.chapters    enable row level security;
alter table public.pages       enable row level security;
alter table public.shelf_items enable row level security;

-- users: everyone can see usernames; you can only create/edit your own row
drop policy if exists "users are readable"      on public.users;
drop policy if exists "users insert own"        on public.users;
drop policy if exists "users update own"        on public.users;
create policy "users are readable" on public.users for select using (true);
create policy "users insert own"   on public.users for insert with check (id = auth.uid());
create policy "users update own"   on public.users for update using (id = auth.uid()) with check (id = auth.uid());

-- books: published books are public; drafts are only visible to their author
drop policy if exists "books readable"   on public.books;
drop policy if exists "books insert own" on public.books;
drop policy if exists "books update own" on public.books;
drop policy if exists "books delete own" on public.books;
create policy "books readable"   on public.books for select using (is_published or author_id = auth.uid());
create policy "books insert own" on public.books for insert with check (author_id = auth.uid());
create policy "books update own" on public.books for update using (author_id = auth.uid()) with check (author_id = auth.uid());
create policy "books delete own" on public.books for delete using (author_id = auth.uid());

-- chapters: follow the book they belong to
drop policy if exists "chapters readable"   on public.chapters;
drop policy if exists "chapters insert own" on public.chapters;
drop policy if exists "chapters update own" on public.chapters;
drop policy if exists "chapters delete own" on public.chapters;
create policy "chapters readable" on public.chapters for select using (
  exists (select 1 from public.books b
          where b.id = chapters.book_id and (b.is_published or b.author_id = auth.uid())));
create policy "chapters insert own" on public.chapters for insert with check (
  exists (select 1 from public.books b where b.id = chapters.book_id and b.author_id = auth.uid()));
create policy "chapters update own" on public.chapters for update
  using (exists (select 1 from public.books b where b.id = chapters.book_id and b.author_id = auth.uid()))
  with check (exists (select 1 from public.books b where b.id = chapters.book_id and b.author_id = auth.uid()));
create policy "chapters delete own" on public.chapters for delete using (
  exists (select 1 from public.books b where b.id = chapters.book_id and b.author_id = auth.uid()));

-- pages: follow the chapter → book they belong to
drop policy if exists "pages readable"   on public.pages;
drop policy if exists "pages insert own" on public.pages;
drop policy if exists "pages update own" on public.pages;
drop policy if exists "pages delete own" on public.pages;
create policy "pages readable" on public.pages for select using (
  exists (select 1 from public.chapters c join public.books b on b.id = c.book_id
          where c.id = pages.chapter_id and (b.is_published or b.author_id = auth.uid())));
create policy "pages insert own" on public.pages for insert with check (
  exists (select 1 from public.chapters c join public.books b on b.id = c.book_id
          where c.id = pages.chapter_id and b.author_id = auth.uid()));
create policy "pages update own" on public.pages for update
  using (exists (select 1 from public.chapters c join public.books b on b.id = c.book_id
                 where c.id = pages.chapter_id and b.author_id = auth.uid()))
  with check (exists (select 1 from public.chapters c join public.books b on b.id = c.book_id
                      where c.id = pages.chapter_id and b.author_id = auth.uid()));
create policy "pages delete own" on public.pages for delete using (
  exists (select 1 from public.chapters c join public.books b on b.id = c.book_id
          where c.id = pages.chapter_id and b.author_id = auth.uid()));

-- shelf_items: your shelf is yours alone
drop policy if exists "shelf own" on public.shelf_items;
create policy "shelf own" on public.shelf_items for all
  using (user_id = auth.uid()) with check (user_id = auth.uid());
