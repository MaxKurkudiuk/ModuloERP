-- Seed script: test catalog items for Stage 6.7 manual Swagger testing.
-- Run: Get-Content scripts/seed-test-items.sql | docker exec -i erp_postgres_db psql -U erp_admin -d modulo_erp_db
-- Safe to re-run: existing codes are skipped (ON CONFLICT DO NOTHING).

INSERT INTO core."Items" ("Code", "Name", "Type", "BasePrice", "CreatedAt")
VALUES
    ('SKU-001', 'Ноутбук', 'Product', 25999.00, NOW()),
    ('SKU-002', 'Консультація', 'Service', 1500.00, NOW()),
    ('SKU-003', 'Монітор', 'Product', 8900.00, NOW())
ON CONFLICT ("Code") DO NOTHING;

-- Show ids needed for POST /api/stocks/adjust:
SELECT "Id", "Code", "Name", "BasePrice"
FROM core."Items"
ORDER BY "Id";
