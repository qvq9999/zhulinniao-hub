-- ============================================================
-- 竹林鸟朱雀 Hub · 免登录反馈模块（Supabase）
-- 用法：Supabase 控制台 → SQL Editor → 新建查询 → 整段粘贴 → Run
-- 可重复执行（表用 if not exists，函数用 create or replace）
--
-- 安全模型：
--   1) 三张表对 anon / authenticated 全部 revoke，直接访问一律拒绝
--   2) 用户端只持有本地随机密钥，服务端存其 SHA-256，函数内部比对归属
--   3) 管理员函数第一行校验登录账号是否在 fb_admins 白名单
-- ============================================================

create extension if not exists pgcrypto with schema extensions;

-- ---------- 表 ----------
create table if not exists public.fb_tickets (
  id           uuid primary key default gen_random_uuid(),
  device_hash  text not null,
  device_label text,
  category     text not null default 'other',
  body         text not null,
  email        text,
  app_version  text,
  os_version   text,
  status       text not null default 'open',
  user_read_at timestamptz,
  created_at   timestamptz not null default now(),
  updated_at   timestamptz not null default now(),
  constraint fb_tickets_cat_chk  check (category in ('bug','play','idea','other')),
  constraint fb_tickets_stat_chk check (status  in ('open','replied','closed')),
  constraint fb_tickets_body_chk check (char_length(body) between 1 and 2000)
);
create index if not exists fb_tickets_hash_idx on public.fb_tickets (device_hash, created_at desc);
create index if not exists fb_tickets_stat_idx on public.fb_tickets (status, created_at desc);

create table if not exists public.fb_msgs (
  id         uuid primary key default gen_random_uuid(),
  ticket_id  uuid not null references public.fb_tickets(id) on delete cascade,
  role       text not null,
  body       text not null,
  created_at timestamptz not null default now(),
  constraint fb_msgs_role_chk check (role in ('user','author')),
  constraint fb_msgs_body_chk check (char_length(body) between 1 and 2000)
);
create index if not exists fb_msgs_ticket_idx on public.fb_msgs (ticket_id, created_at);

create table if not exists public.fb_admins (
  email      text primary key,
  created_at timestamptz not null default now()
);

alter table public.fb_tickets enable row level security;
alter table public.fb_msgs    enable row level security;
alter table public.fb_admins  enable row level security;

revoke all on public.fb_tickets from anon, authenticated;
revoke all on public.fb_msgs    from anon, authenticated;
revoke all on public.fb_admins  from anon, authenticated;

-- ---------- 基础函数 ----------
create or replace function public.fb_hash(p_secret text)
returns text
language sql
immutable
set search_path = public, extensions, pg_temp
as $$
  select encode(extensions.digest(p_secret, 'sha256'), 'hex');
$$;

create or replace function public.fb_is_admin()
returns boolean
language sql
stable
security definer
set search_path = public, extensions, pg_temp
as $$
  select exists (
    select 1
    from public.fb_admins a
    where lower(a.email) = lower(coalesce(auth.jwt() ->> 'email', ''))
  );
$$;

-- ---------- 用户端：提交 ----------
create or replace function public.fb_submit(
  p_secret   text,
  p_category text,
  p_body     text,
  p_email    text default null,
  p_app      text default null,
  p_os       text default null,
  p_label    text default null
) returns json
language plpgsql
security definer
set search_path = public, extensions, pg_temp
as $$
declare
  h   text;
  tid uuid;
  cnt int;
begin
  if p_secret is null or char_length(p_secret) < 32 then
    raise exception 'FB_BAD_SECRET';
  end if;
  if p_body is null or char_length(btrim(p_body)) < 5 then
    raise exception 'FB_BODY_TOO_SHORT';
  end if;
  if char_length(p_body) > 2000 then
    raise exception 'FB_BODY_TOO_LONG';
  end if;
  if p_category is null or p_category not in ('bug','play','idea','other') then
    raise exception 'FB_BAD_CATEGORY';
  end if;
  if p_email is not null and btrim(p_email) <> ''
     and btrim(p_email) !~* '^[^@[:space:]]+@[^@[:space:]]+\.[^@[:space:]]+$' then
    raise exception 'FB_BAD_EMAIL';
  end if;

  h := public.fb_hash(p_secret);

  select count(*) into cnt
    from public.fb_tickets
   where device_hash = h and created_at > now() - interval '1 hour';
  if cnt >= 5 then
    raise exception 'FB_RATE_LIMIT';
  end if;

  insert into public.fb_tickets(device_hash, device_label, category, body, email, app_version, os_version)
  values (
    h,
    nullif(left(btrim(coalesce(p_label, '')), 40), ''),
    p_category,
    btrim(p_body),
    nullif(left(btrim(coalesce(p_email, '')), 120), ''),
    nullif(left(btrim(coalesce(p_app, '')), 40), ''),
    nullif(left(btrim(coalesce(p_os,  '')), 60), '')
  )
  returning id into tid;

  insert into public.fb_msgs(ticket_id, role, body) values (tid, 'user', btrim(p_body));

  return json_build_object('id', tid);
end $$;

-- ---------- 用户端：我的列表 ----------
create or replace function public.fb_list(p_secret text)
returns json
language plpgsql
security definer
set search_path = public, extensions, pg_temp
as $$
declare
  h   text;
  res json;
begin
  if p_secret is null or char_length(p_secret) < 32 then
    raise exception 'FB_BAD_SECRET';
  end if;
  h := public.fb_hash(p_secret);

  select coalesce(json_agg(row_to_json(x) order by x.last_at desc nulls last), '[]'::json)
    into res
  from (
    select t.id,
           t.category,
           t.status,
           t.body,
           t.created_at,
           t.updated_at,
           (select m.created_at from public.fb_msgs m
             where m.ticket_id = t.id order by m.created_at desc limit 1) as last_at,
           (select m.body from public.fb_msgs m
             where m.ticket_id = t.id order by m.created_at desc limit 1) as last_body,
           (select count(*) from public.fb_msgs m
             where m.ticket_id = t.id
               and m.role = 'author'
               and m.created_at > coalesce(t.user_read_at, t.created_at)) as unread
      from public.fb_tickets t
     where t.device_hash = h
  ) x;

  return res;
end $$;

-- ---------- 用户端：某条工单的完整对话 ----------
create or replace function public.fb_thread(p_secret text, p_id uuid)
returns json
language plpgsql
security definer
set search_path = public, extensions, pg_temp
as $$
declare
  h    text;
  t    public.fb_tickets;
  msgs json;
begin
  if p_secret is null or char_length(p_secret) < 32 then
    raise exception 'FB_BAD_SECRET';
  end if;
  h := public.fb_hash(p_secret);

  select * into t
    from public.fb_tickets
   where id = p_id and device_hash = h;
  if t.id is null then
    raise exception 'FB_NOT_FOUND';
  end if;

  select coalesce(json_agg(row_to_json(m) order by m.created_at), '[]'::json)
    into msgs
  from public.fb_msgs m
   where m.ticket_id = t.id;

  update public.fb_tickets set user_read_at = now() where id = t.id;

  return json_build_object('ticket', row_to_json(t), 'msgs', msgs);
end $$;

-- ---------- 用户端：在自己的工单里继续说话 ----------
create or replace function public.fb_reply(p_secret text, p_id uuid, p_body text)
returns json
language plpgsql
security definer
set search_path = public, extensions, pg_temp
as $$
declare
  h text;
  t public.fb_tickets;
begin
  if p_secret is null or char_length(p_secret) < 32 then
    raise exception 'FB_BAD_SECRET';
  end if;
  if p_body is null or char_length(btrim(p_body)) < 1 then
    raise exception 'FB_EMPTY';
  end if;
  if char_length(p_body) > 2000 then
    raise exception 'FB_BODY_TOO_LONG';
  end if;

  h := public.fb_hash(p_secret);

  select * into t
    from public.fb_tickets
   where id = p_id and device_hash = h;
  if t.id is null then
    raise exception 'FB_NOT_FOUND';
  end if;
  if t.status = 'closed' then
    raise exception 'FB_CLOSED';
  end if;

  insert into public.fb_msgs(ticket_id, role, body) values (t.id, 'user', btrim(p_body));
  update public.fb_tickets
     set status = 'open', updated_at = now(), user_read_at = now()
   where id = t.id;

  return json_build_object('ok', true);
end $$;

-- ---------- 管理端：列表 ----------
create or replace function public.admin_list(p_status text default null)
returns json
language plpgsql
security definer
set search_path = public, extensions, pg_temp
as $$
declare
  res json;
begin
  if not public.fb_is_admin() then
    raise exception 'FB_FORBIDDEN';
  end if;

  select coalesce(json_agg(row_to_json(x) order by x.last_at desc nulls last), '[]'::json)
    into res
  from (
    select t.id,
           t.category,
           t.status,
           t.body,
           t.email,
           t.device_label,
           t.app_version,
           t.os_version,
           t.created_at,
           t.updated_at,
           (select m.created_at from public.fb_msgs m
             where m.ticket_id = t.id order by m.created_at desc limit 1) as last_at,
           (select count(*) from public.fb_msgs m where m.ticket_id = t.id) as msg_count
      from public.fb_tickets t
     where p_status is null or t.status = p_status
  ) x;

  return res;
end $$;

-- ---------- 管理端：详情 ----------
create or replace function public.admin_thread(p_id uuid)
returns json
language plpgsql
security definer
set search_path = public, extensions, pg_temp
as $$
declare
  t    public.fb_tickets;
  msgs json;
begin
  if not public.fb_is_admin() then
    raise exception 'FB_FORBIDDEN';
  end if;

  select * into t from public.fb_tickets where id = p_id;
  if t.id is null then
    raise exception 'FB_NOT_FOUND';
  end if;

  select coalesce(json_agg(row_to_json(m) order by m.created_at), '[]'::json)
    into msgs
  from public.fb_msgs m
   where m.ticket_id = t.id;

  return json_build_object('ticket', row_to_json(t), 'msgs', msgs);
end $$;

-- ---------- 管理端：回复 ----------
create or replace function public.admin_reply(p_id uuid, p_body text)
returns json
language plpgsql
security definer
set search_path = public, extensions, pg_temp
as $$
declare
  t public.fb_tickets;
begin
  if not public.fb_is_admin() then
    raise exception 'FB_FORBIDDEN';
  end if;
  if p_body is null or char_length(btrim(p_body)) < 1 then
    raise exception 'FB_EMPTY';
  end if;
  if char_length(p_body) > 2000 then
    raise exception 'FB_BODY_TOO_LONG';
  end if;

  select * into t from public.fb_tickets where id = p_id;
  if t.id is null then
    raise exception 'FB_NOT_FOUND';
  end if;

  insert into public.fb_msgs(ticket_id, role, body) values (t.id, 'author', btrim(p_body));
  update public.fb_tickets
     set status = 'replied', updated_at = now()
   where id = t.id;

  return json_build_object('ok', true);
end $$;

-- ---------- 管理端：关闭 ----------
create or replace function public.admin_close(p_id uuid)
returns json
language plpgsql
security definer
set search_path = public, extensions, pg_temp
as $$
begin
  if not public.fb_is_admin() then
    raise exception 'FB_FORBIDDEN';
  end if;
  update public.fb_tickets
     set status = 'closed', updated_at = now()
   where id = p_id;
  return json_build_object('ok', true);
end $$;

-- ---------- 权限收口 ----------
revoke all on function public.fb_hash(text)                        from public;
revoke all on function public.fb_is_admin()                        from public;
revoke all on function public.fb_submit(text,text,text,text,text,text,text) from public;
revoke all on function public.fb_list(text)                        from public;
revoke all on function public.fb_thread(text,uuid)                 from public;
revoke all on function public.fb_reply(text,uuid,text)             from public;
revoke all on function public.admin_list(text)                     from public;
revoke all on function public.admin_thread(uuid)                   from public;
revoke all on function public.admin_reply(uuid,text)               from public;
revoke all on function public.admin_close(uuid)                    from public;

grant execute on function public.fb_submit(text,text,text,text,text,text,text) to anon, authenticated;
grant execute on function public.fb_list(text)                        to anon, authenticated;
grant execute on function public.fb_thread(text,uuid)                 to anon, authenticated;
grant execute on function public.fb_reply(text,uuid,text)             to anon, authenticated;

grant execute on function public.admin_list(text)                     to authenticated;
grant execute on function public.admin_thread(uuid)                   to authenticated;
grant execute on function public.admin_reply(uuid,text)               to authenticated;
grant execute on function public.admin_close(uuid)                    to authenticated;

-- ============================================================
-- 建完后，把管理员邮箱加进白名单（换成你自己的邮箱，必须与
-- Authentication → Users 里建的账号一致）：
--
--   insert into public.fb_admins(email) values ('you@example.com')
--   on conflict (email) do nothing;
--
-- 管理员账号创建位置：Authentication → Users → Add user
--   填邮箱 + 密码，勾选 Auto Confirm User
-- ============================================================
