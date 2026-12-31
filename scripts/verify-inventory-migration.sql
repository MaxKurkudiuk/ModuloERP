-- Stage 32 Крок 3: post-migration verification for the erp_inventory split.
--
-- Run the SAME script against both databases and compare the outputs:
--
--   Get-Content scripts/verify-inventory-migration.sql -Raw |
--     docker exec -i erp_postgres_db psql -U erp_admin -d modulo_erp_db -tA
--   Get-Content scripts/verify-inventory-migration.sql -Raw |
--     docker exec -i erp_postgres_db psql -U erp_admin -d erp_inventory -tA
--
-- Expected after the data move: identical row counts, max(Id), Quantity sums
-- and movement aggregates; on erp_inventory the identity sequences must sit
-- beyond the copied max(Id) (the move procedure's pg_dump --column-inserts
-- emits its own setval calls for that; a manual ALTER COLUMN ... RESTART WITH
-- max+1 is only a fallback if they are missing). The old modulo_erp_db.inventory
-- schema is intentionally left in place until Stage 33/38 (rollback safety) —
-- it must simply stop receiving new writes once both processes read/write
-- erp_inventory.
--
-- Note (db-migrations review M1): modulo_erp_db's shared public.__EFMigrationsHistory
-- still lists the four Inventory migration ids — residue of the pre-split shared
-- history, NOT the source of truth. If ConnectionStrings:Inventory is ever
-- pointed back at modulo_erp_db (debug/rollback attempt), `dotnet ef database
-- update --context InventoryDbContext` would silently no-op against those stale
-- rows and a future fifth migration would land in the old schema, diverging the
-- two live databases. Clean these four rows out when the old schema is dropped
-- (Stage 38).

\echo === row counts / max Id / quantity sums ===
SELECT 'Warehouses'     AS tbl, count(*) AS rows, coalesce(max("Id"), 0) AS max_id, NULL::numeric AS sum_quantity FROM inventory."Warehouses"
UNION ALL
SELECT 'Stocks',         count(*), coalesce(max("Id"), 0), coalesce(sum("Quantity"), 0) FROM inventory."Stocks"
UNION ALL
SELECT 'StockMovements', count(*), coalesce(max("Id"), 0), coalesce(sum("Quantity"), 0) FROM inventory."StockMovements"
ORDER BY tbl;

\echo === identity sequences (last allocated value; must exceed max Id on erp_inventory) ===
SELECT c.relname AS table_name,
       pg_sequence_last_value(
           pg_get_serial_sequence('inventory.' || quote_ident(c.relname), 'Id')::regclass
       ) AS sequence_last_value
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'inventory'
  AND c.relkind = 'r'
  AND c.relname IN ('Warehouses', 'Stocks', 'StockMovements')
ORDER BY c.relname;

\echo === stock quantity checksum per (warehouse, item) — sorted dump for diffing ===
SELECT "WarehouseId", "ItemId", "Quantity"
FROM inventory."Stocks"
ORDER BY "WarehouseId", "ItemId";

\echo === movement aggregate per type — sorted dump for diffing ===
SELECT "Type", count(*) AS rows, coalesce(sum("Quantity"), 0) AS sum_quantity,
       min("CreatedAt") AS first_created, max("CreatedAt") AS last_created
FROM inventory."StockMovements"
GROUP BY "Type"
ORDER BY "Type";
