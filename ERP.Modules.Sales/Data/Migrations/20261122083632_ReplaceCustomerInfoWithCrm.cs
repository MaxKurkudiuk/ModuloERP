using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Modules.Sales.Data.Migrations
{
    /// <summary>
    /// Stage 21, Step 3: replaces the free-form <c>jsonb</c> <c>CustomerInfo</c>
    /// blob with a CRM customer reference plus name/phone snapshots and the
    /// discount/points breakdown.
    /// <para>
    /// The backfill runs inside the migration, so the drop of
    /// <c>CustomerInfo</c> happens only after every legacy order has been
    /// attached to a <c>crm."Customers"</c> row. It depends on the CRM
    /// migrations having run first (TestFixture and the README enforce
    /// <c>CrmDbContext</c> before <c>SalesDbContext</c>).
    /// </para>
    /// </summary>
    public partial class ReplaceCustomerInfoWithCrm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) Add the new columns as nullable, backfill, then tighten.
            //    Adding them NOT NULL with a DEFAULT would hide a broken
            //    backfill behind an empty-string snapshot.
            migrationBuilder.AddColumn<int>(
                name: "CustomerId",
                schema: "sales",
                table: "Orders",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerName",
                schema: "sales",
                table: "Orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerPhone",
                schema: "sales",
                table: "Orders",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Subtotal",
                schema: "sales",
                table: "Orders",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountPercent",
                schema: "sales",
                table: "Orders",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                schema: "sales",
                table: "Orders",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PointsRedeemed",
                schema: "sales",
                table: "Orders",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PointsDiscountAmount",
                schema: "sales",
                table: "Orders",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CreatedAt",
                schema: "sales",
                table: "Orders",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CustomerId",
                schema: "sales",
                table: "Orders",
                column: "CustomerId");

            // 2) Backfill. Legacy keys are lowercase from Angular, but older
            //    samples used PascalCase, so both are accepted.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF to_regclass('crm."Customers"') IS NULL THEN
                        RAISE EXCEPTION
                            'crm schema is missing: apply CrmDbContext migrations before SalesDbContext (Stage 21).';
                    END IF;
                END $$;

                -- Parsed customer data per legacy order.
                CREATE TEMP TABLE _crm_orders ON COMMIT DROP AS
                SELECT
                    o."Id" AS order_id,
                    o."CreatedAt" AS created_at,
                    o."TotalAmount" AS total_amount,
                    o."Status" AS status,
                    NULLIF(btrim(COALESCE(o."CustomerInfo"->>'name', o."CustomerInfo"->>'Name')), '') AS raw_name,
                    NULLIF(btrim(COALESCE(o."CustomerInfo"->>'phone', o."CustomerInfo"->>'Phone')), '') AS raw_phone,
                    NULLIF(btrim(COALESCE(o."CustomerInfo"->>'address', o."CustomerInfo"->>'Address')), '') AS raw_address
                FROM sales."Orders" o;

                -- Normalize the phone to the same +380XXXXXXXXX shape the CRM
                -- validators and the unique index rely on.
                CREATE TEMP TABLE _crm_parsed ON COMMIT DROP AS
                SELECT
                    b.order_id,
                    b.created_at,
                    b.total_amount,
                    b.status,
                    b.raw_name,
                    b.raw_phone,
                    b.raw_address,
                    CASE
                        WHEN digits ~ '^380[0-9]{9}$' THEN '+' || digits
                        WHEN digits ~ '^0[0-9]{9}$'   THEN '+38' || digits
                        WHEN digits ~ '^[0-9]{9}$'    THEN '+380' || digits
                        ELSE NULL
                    END AS phone
                FROM (
                    SELECT b.*, regexp_replace(COALESCE(b.raw_phone, ''), '[^0-9]', '', 'g') AS digits
                    FROM _crm_orders b
                ) b;

                ALTER TABLE _crm_parsed ADD COLUMN group_key text;
                UPDATE _crm_parsed
                SET group_key = CASE
                    WHEN phone IS NOT NULL THEN 'p:' || phone
                    WHEN raw_name IS NOT NULL THEN 'n:' || lower(raw_name)
                    ELSE 'o:' || order_id::text
                END;

                -- One customer per normalized phone, else per name, else per order.
                CREATE TEMP TABLE _crm_group_data ON COMMIT DROP AS
                SELECT
                    group_key,
                    MIN(order_id) AS first_order_id,
                    MIN(created_at) AS first_created_at,
                    (array_agg(raw_name ORDER BY order_id) FILTER (WHERE raw_name IS NOT NULL))[1] AS name,
                    (array_agg(phone ORDER BY order_id))[1] AS phone,
                    (array_agg(raw_address ORDER BY order_id) FILTER (WHERE raw_address IS NOT NULL))[1] AS address,
                    COUNT(*) FILTER (WHERE status IN ('Paid', 'Shipped'))::int AS orders_count,
                    COALESCE(SUM(total_amount) FILTER (WHERE status IN ('Paid', 'Shipped')), 0) AS total_spent,
                    COALESCE(SUM(total_amount) FILTER (WHERE status = 'Pending'), 0) AS pipeline_amount,
                    MIN(created_at) FILTER (WHERE status IN ('Paid', 'Shipped')) AS first_order_at,
                    MAX(created_at) FILTER (WHERE status IN ('Paid', 'Shipped')) AS last_order_at
                FROM _crm_parsed
                GROUP BY group_key;

                CREATE TEMP TABLE _crm_groups (
                    group_key text PRIMARY KEY,
                    customer_id integer NOT NULL
                );

                -- Insert customers one by one to capture the generated ids
                -- (the Code default uses crm."CustomerCodeSeq", so it is omitted).
                DO $$
                DECLARE
                    g record;
                    new_customer_id integer;
                BEGIN
                    FOR g IN SELECT * FROM _crm_group_data LOOP
                        -- Reuse a customer that survived an earlier Down/Up cycle
                        -- (CRM rows are intentionally kept by Down). Matching is
                        -- by normalized phone, else by lower-cased name.
                        SELECT c."Id" INTO new_customer_id
                        FROM crm."Customers" c
                        WHERE (g.phone IS NOT NULL AND c."Phone" = g.phone)
                           OR (g.phone IS NULL AND g.name IS NOT NULL
                               AND lower(c."Name") = lower(g.name))
                        ORDER BY c."Id"
                        LIMIT 1;

                        IF new_customer_id IS NULL THEN
                            INSERT INTO crm."Customers"
                                ("Name", "Phone", "Address", "Status", "OrdersCount",
                                 "TotalSpent", "PipelineAmount", "FirstOrderAt", "LastOrderAt",
                                 "RfmScore", "RfmSegment", "CreatedAt", "UpdatedAt")
                            VALUES (
                                COALESCE(left(g.name, 200), 'Клієнт #' || g.first_order_id),
                                g.phone,
                                left(g.address, 500),
                                'Active',
                                g.orders_count,
                                g.total_spent,
                                g.pipeline_amount,
                                g.first_order_at,
                                g.last_order_at,
                                '111',
                                'New',
                                g.first_created_at,
                                now())
                            RETURNING "Id" INTO new_customer_id;
                        END IF;

                        INSERT INTO _crm_groups (group_key, customer_id)
                        VALUES (g.group_key, new_customer_id);
                    END LOOP;
                END $$;

                -- CRM-side order projection (Step 5 handlers maintain it for new orders).
                INSERT INTO crm."CustomerOrders"
                    ("OrderId", "CustomerId", "TotalAmount", "Status", "OrderedAt",
                     "RevenueAt", "CancelledAt", "PointsEarned", "PointsRedeemed",
                     "CreatedAt", "UpdatedAt")
                SELECT
                    p.order_id,
                    m.customer_id,
                    p.total_amount,
                    p.status,
                    p.created_at,
                    CASE WHEN p.status IN ('Paid', 'Shipped') THEN p.created_at END,
                    CASE WHEN p.status = 'Cancelled' THEN p.created_at END,
                    CASE WHEN p.status IN ('Paid', 'Shipped')
                         THEN floor(p.total_amount / 100)::int
                         ELSE 0 END,
                    0,
                    now(),
                    now()
                FROM _crm_parsed p
                JOIN _crm_groups m ON m.group_key = p.group_key
                ON CONFLICT ("OrderId") DO NOTHING;

                -- Every customer gets a Bronze account; Step 4 recalculates tiers.
                INSERT INTO crm."LoyaltyAccounts"
                    ("CustomerId", "PointsBalance", "Tier", "TotalEarned", "TotalRedeemed", "UpdatedAt")
                SELECT
                    m.customer_id,
                    COALESCE(SUM(CASE WHEN p.status IN ('Paid', 'Shipped')
                                      THEN floor(p.total_amount / 100)::int ELSE 0 END), 0),
                    'Bronze',
                    COALESCE(SUM(CASE WHEN p.status IN ('Paid', 'Shipped')
                                      THEN floor(p.total_amount / 100)::int ELSE 0 END), 0),
                    0,
                    now()
                FROM _crm_groups m
                JOIN _crm_parsed p ON p.group_key = m.group_key
                GROUP BY m.customer_id
                ON CONFLICT ("CustomerId") DO NOTHING;

                -- One audit entry per customer that actually earned points.
                INSERT INTO crm."LoyaltyTransactions"
                    ("CustomerId", "OrderId", "Type", "Points", "Reason", "CreatedAt")
                SELECT
                    m.customer_id,
                    NULL,
                    'Backfill',
                    SUM(CASE WHEN p.status IN ('Paid', 'Shipped')
                             THEN floor(p.total_amount / 100)::int ELSE 0 END),
                    'Початкові бали з міграції Stage 21',
                    now()
                FROM _crm_groups m
                JOIN _crm_parsed p ON p.group_key = m.group_key
                GROUP BY m.customer_id
                HAVING SUM(CASE WHEN p.status IN ('Paid', 'Shipped')
                                THEN floor(p.total_amount / 100)::int ELSE 0 END) > 0;

                -- Attach every order to its customer and fill the snapshot.
                -- Legacy orders had no discount, so subtotal == total.
                UPDATE sales."Orders" o
                SET "CustomerId" = m.customer_id,
                    "CustomerName" = c."Name",
                    "CustomerPhone" = COALESCE(c."Phone", ''),
                    "Subtotal" = o."TotalAmount",
                    "DiscountPercent" = 0,
                    "DiscountAmount" = 0,
                    "PointsRedeemed" = 0,
                    "PointsDiscountAmount" = 0
                FROM _crm_parsed p
                JOIN _crm_groups m ON m.group_key = p.group_key
                JOIN crm."Customers" c ON c."Id" = m.customer_id
                WHERE o."Id" = p.order_id;
                """);

            // 3) Tighten the snapshot columns now that every row is filled.
            migrationBuilder.AlterColumn<string>(
                name: "CustomerName",
                schema: "sales",
                table: "Orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CustomerPhone",
                schema: "sales",
                table: "Orders",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Subtotal",
                schema: "sales",
                table: "Orders",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,2)",
                oldPrecision: 10,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "DiscountPercent",
                schema: "sales",
                table: "Orders",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,2)",
                oldPrecision: 10,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "DiscountAmount",
                schema: "sales",
                table: "Orders",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,2)",
                oldPrecision: 10,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "PointsRedeemed",
                schema: "sales",
                table: "Orders",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "PointsDiscountAmount",
                schema: "sales",
                table: "Orders",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,2)",
                oldPrecision: 10,
                oldScale: 2,
                oldNullable: true);

            // 4) Only now is the legacy blob redundant.
            migrationBuilder.DropColumn(
                name: "CustomerInfo",
                schema: "sales",
                table: "Orders");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomerInfo",
                schema: "sales",
                table: "Orders",
                type: "jsonb",
                nullable: true);

            // Best-effort snapshot restore. CRM data is intentionally kept.
            migrationBuilder.Sql("""
                UPDATE sales."Orders"
                SET "CustomerInfo" = jsonb_strip_nulls(jsonb_build_object(
                    'name', NULLIF("CustomerName", ''),
                    'phone', NULLIF("CustomerPhone", '')));
                """);

            migrationBuilder.AlterColumn<string>(
                name: "CustomerInfo",
                schema: "sales",
                table: "Orders",
                type: "jsonb",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "jsonb",
                oldNullable: true);

            migrationBuilder.DropIndex(
                name: "IX_Orders_CreatedAt",
                schema: "sales",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_CustomerId",
                schema: "sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CustomerId",
                schema: "sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CustomerName",
                schema: "sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CustomerPhone",
                schema: "sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                schema: "sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DiscountPercent",
                schema: "sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PointsDiscountAmount",
                schema: "sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PointsRedeemed",
                schema: "sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "Subtotal",
                schema: "sales",
                table: "Orders");
        }
    }
}
