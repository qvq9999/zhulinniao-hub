-- 清理「反馈」功能界面自检留下的演示工单
-- 在 Supabase → SQL Editor 里执行一次即可；只删除 2026-12-12 当天造的演示数据

-- 1) 先删回复消息
delete from fb_msgs
where ticket_id in (
  select id from fb_tickets
  where created_at >= '2026-12-12'
    and (
      body like '%[自检]%'
      or body like '%[闭环自检]%'
      or body like '%安装 2.0.8 之后%'
      or body like '%希望均衡器能记住每个耳机型号%'
    )
);

-- 2) 再删工单本身
delete from fb_tickets
where created_at >= '2026-12-12'
  and (
    body like '%[自检]%'
    or body like '%[闭环自检]%'
    or body like '%安装 2.0.8 之后%'
    or body like '%希望均衡器能记住每个耳机型号%'
  );

-- 3) 确认剩余数量（正常应为 0）
select count(*) as remaining from fb_tickets;
