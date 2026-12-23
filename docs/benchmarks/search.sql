-- Times the searches in docs/benchmarks.md. The queries are the ones that LogSearch.cs builds.
-- Run it twice and use the second result, so that the data is in memory both times.
\set QUIET on
\pset tuples_only on
select now() - interval '24 hours' as from, now() as to, now() - interval '23 hours' as old \gset
\set select 'explain (analyze, costs off, timing off, buffers off) select id, timestamp, received_at, source, host, severity, message, attributes::text from logs where timestamp >= ' :'from'
\set search :select ' and timestamp < ' :'to'
\set page 'order by timestamp desc, id desc limit 101'

\echo '\n== No filters'
:search :page;
\echo '\n== Errors only'
:search and severity >= 5 :page;
\echo '\n== Text: timeout'
:search and message ilike '%timeout%' :page;
\echo '\n== Text that is in most lines: answered'
:search and message ilike '%answered%' :page;
\echo '\n== Text that is in one or two lines: products/4242 answered'
:search and message ilike '%products/4242 answered%' :page;
\echo '\n== Text that is not there: zebra'
:search and message ilike '%zebra%' :page;
\echo '\n== Text that is not there, made of common words: answered 500'
:search and message ilike '%answered 500%' :page;
\echo '\n== Errors with text and app: basket'
:search and source = 'shop' and severity >= 5 and message ilike '%basket%' :page;
\echo '\n== A page from 23 hours ago'
:select and timestamp <= :'old' and (timestamp, id) < (:'old', 'ffffffff-ffff-ffff-ffff-ffffffffffff') :page;
\echo '\n== Text that the index cannot help with: ---'
:search and message ilike '%---%' :page;
