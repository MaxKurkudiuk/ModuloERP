# Stage 32 Крок 5 (cutover): temporary reconciliation job.
#
# Compares the live inventory state against the Analytics projection and
# verifies the cutover invariants while both hosts share erp_inventory:
#
#   1. Stock parity — erp_inventory.inventory."Stocks" vs
#      modulo_erp_db.analytics."StockLevelReadModels" per (WarehouseId, ItemId).
#      A quantity mismatch is EXPECTED LAG when the analytics row is older than
#      the latest stock movement for that pair (the projector consumes facts
#      asynchronously); mismatches without a newer movement are DIVERGENCES.
#   2. Legacy freeze — modulo_erp_db.inventory must receive no new rows after
#      the cutover timestamp (the old schema stays until Stage 33/38 for
#      rollback safety, but nothing may write to it).
#   3. Outbox lag — oldest un-dispatched inventory."OutboxMessage" row older
#      than -LagSeconds means the service bus is not draining.
#   4. RabbitMQ — queue depth per queue plus dead-letter (DLQ) depth via the
#      management API; DLQ > 0 or a missing consumer on erp-inventory-* queues
#      is a failure.
#
# Exit code: 0 = healthy, 1 = divergence found (wire this to an alert/Task
# Scheduler run during the stabilization period).
#
# Usage (dev stack running):
#   ./scripts/reconcile-inventory-cutover.ps1 -CutoverAt "2026-12-31T00:00:00Z"
#   ./scripts/reconcile-inventory-cutover.ps1 -SkipRabbit   # no broker checks
#
# Prerequisites: Docker Desktop running (psql runs inside erp_postgres_db),
# RabbitMQ management API reachable (skip with -SkipRabbit).

[CmdletBinding()]
param(
    [string]$Container = "erp_postgres_db",
    [string]$MainDb = "modulo_erp_db",
    [string]$InventoryDb = "erp_inventory",

    # Cutover moment (ISO 8601). The legacy-freeze check is skipped when empty.
    [string]$CutoverAt = "",

    # Un-dispatched outbox rows older than this many seconds are lag.
    [int]$LagSeconds = 300,

    # RabbitMQ management API. The password falls back to the RABBITMQ_PASSWORD
    # environment variable — export it in the shell before running (the compose
    # .env file is a Docker-side mechanism and is NOT visible to this script).
    [string]$RabbitManagementUri = "http://localhost:15672",
    [string]$RabbitUser = "erp",
    [string]$RabbitPass = "",
    [switch]$SkipRabbit
)

if ([string]::IsNullOrEmpty($RabbitPass)) {
    $RabbitPass = if ($env:RABBITMQ_PASSWORD) { $env:RABBITMQ_PASSWORD } else { "erp_dev_password" }
}

# Validate the cutover timestamp once (operator typo must not silently fake the
# legacy-freeze verdict); re-emit as ISO-8601 so the psql literal is safe.
$cutoverSql = ""
if (-not [string]::IsNullOrWhiteSpace($CutoverAt)) {
    $parsedCutover = [datetime]::Parse(
        $CutoverAt,
        [System.Globalization.CultureInfo]::InvariantCulture,
        [System.Globalization.DateTimeStyles]::AdjustToUniversal -bor [System.Globalization.DateTimeStyles]::AssumeUniversal)
    $cutoverSql = $parsedCutover.ToString("yyyy-MM-dd HH:mm:ssZ")
}

$ErrorActionPreference = "Stop"
$failures = [System.Collections.Generic.List[string]]::new()

function Invoke-Psql {
    param([string]$Database, [string]$Sql)

    # Native stderr must not abort the script: under the default
    # $ErrorActionPreference='Stop' PowerShell 5.1 turns the first stderr line
    # into a NativeCommandError. Scope 'Continue' to the native call and rely
    # on $LASTEXITCODE for the verdict.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = $Sql | docker exec -i $Container psql -U erp_admin -d $Database -tA -F "|" 2>&1
    } finally {
        $ErrorActionPreference = $previous
    }

    if ($LASTEXITCODE -ne 0) {
        throw "psql against $Database failed: $($output -join ' ')"
    }

    # One element per result line (stderr ErrorRecords filtered out).
    return @($output | Where-Object { $_ -is [string] })
}

function Parse-Rows {
    param([object[]]$Raw, [int]$ColumnCount)

    $lines = @($Raw | ForEach-Object { "$_" -split "`r`n|`n" })
    foreach ($text in $lines) {
        $text = $text.TrimEnd("`r")
        if ([string]::IsNullOrWhiteSpace($text)) { continue }
        $parts = $text -split "\|", $ColumnCount
        if ($parts.Count -eq $ColumnCount) { , $parts }
    }
}

Write-Host "=== 1. Stock parity: erp_inventory vs Analytics projection ===" -ForegroundColor Cyan

# Dates are rendered as UTC ISO-8601 text (to_char) so PowerShell parsing is
# independent of the server's DateStyle/extra_float_digits settings.
$stocksRaw = Invoke-Psql -Database $InventoryDb -Sql @"
SELECT s."WarehouseId", s."ItemId", s."Quantity",
       to_char(s."UpdatedAt" AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS.MS')
FROM inventory."Stocks" s
ORDER BY s."WarehouseId", s."ItemId";
"@
$movesRaw = Invoke-Psql -Database $InventoryDb -Sql @"
SELECT item_id, warehouse_id, to_char(max(created_at) AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS.MS')
FROM (
    SELECT "ItemId" AS item_id, "SourceWarehouseId" AS warehouse_id, "CreatedAt" AS created_at
    FROM inventory."StockMovements"
    UNION ALL
    SELECT "ItemId", "TargetWarehouseId", "CreatedAt"
    FROM inventory."StockMovements"
    WHERE "TargetWarehouseId" IS NOT NULL
) t
GROUP BY item_id, warehouse_id;
"@
$analyticsRaw = Invoke-Psql -Database $MainDb -Sql @"
SELECT "WarehouseId", "ItemId", "Quantity",
       to_char("UpdatedAt" AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS.MS')
FROM analytics."StockLevelReadModels";
"@

$stocks = @{}
foreach ($r in Parse-Rows -Raw $stocksRaw -ColumnCount 4) {
    $stocks["$($r[0]):$($r[1])"] = [pscustomobject]@{
        Quantity  = [int]$r[2]
        UpdatedAt = [datetime]::Parse($r[3], [System.Globalization.CultureInfo]::InvariantCulture, [System.Globalization.DateTimeStyles]::AdjustToUniversal -bor [System.Globalization.DateTimeStyles]::AssumeUniversal)
    }
}

# Grace window: pairs with inventory activity newer than this cutoff are
# "pending projection" (the projector consumes facts asynchronously and
# creates StockLevelReadModels rows on demand); only settled pairs get the
# strict divergence classification. Stocks."UpdatedAt" counts as activity too —
# a name-only re-projection must not mask a real quantity lag.
$cutoff = [datetime]::UtcNow.AddSeconds(-$LagSeconds)
$lastMove = @{}
foreach ($r in Parse-Rows -Raw $movesRaw -ColumnCount 3) {
    $lastMove["$($r[1]):$($r[0])"] = [datetime]::Parse($r[2], [System.Globalization.CultureInfo]::InvariantCulture, [System.Globalization.DateTimeStyles]::AdjustToUniversal -bor [System.Globalization.DateTimeStyles]::AssumeUniversal)
}
$analytics = @{}
foreach ($r in Parse-Rows -Raw $analyticsRaw -ColumnCount 4) {
    $analytics["$($r[0]):$($r[1])"] = [pscustomobject]@{
        Quantity  = [int]$r[2]
        UpdatedAt = [datetime]::Parse($r[3], [System.Globalization.CultureInfo]::InvariantCulture, [System.Globalization.DateTimeStyles]::AdjustToUniversal -bor [System.Globalization.DateTimeStyles]::AssumeUniversal)
    }
}

$keys = @($stocks.Keys) + @($analytics.Keys) | Sort-Object -Unique
$lagCount = 0
$divergences = [System.Collections.Generic.List[string]]::new()
foreach ($key in $keys) {
    $inStocks = $stocks.ContainsKey($key)
    $inAnalytics = $analytics.ContainsKey($key)

    # Newest inventory-side activity for this pair: the last movement or the
    # stock-row update (a rename bumps Stocks."UpdatedAt" without a quantity
    # change, so it must keep the pair "pending" instead of faking strictness).
    $lastActivity = if ($inStocks) { $stocks[$key].UpdatedAt } else { [datetime]::MinValue }
    if ($lastMove.ContainsKey($key) -and $lastMove[$key] -gt $lastActivity) {
        $lastActivity = $lastMove[$key]
    }
    $pending = $lastActivity -gt $cutoff

    if ($inStocks -and -not $inAnalytics) {
        if ($pending) {
            $lagCount++
        } else {
            $divergences.Add("missing in analytics (settled): $key (quantity $($stocks[$key].Quantity))")
        }
        continue
    }
    if (-not $inStocks -and $inAnalytics) {
        $divergences.Add("missing in inventory: $key (quantity $($analytics[$key].Quantity))")
        continue
    }
    if ($stocks[$key].Quantity -ne $analytics[$key].Quantity) {
        $movedAt = if ($lastMove.ContainsKey($key)) { $lastMove[$key] } else { [datetime]::MinValue }
        if ($pending) {
            $lagCount++
        } elseif ($analytics[$key].UpdatedAt -ge $movedAt) {
            $divergences.Add(
                "quantity mismatch (settled): $key inventory=$($stocks[$key].Quantity) analytics=$($analytics[$key].Quantity) " +
                "(analytics UpdatedAt $($analytics[$key].UpdatedAt.ToString("o")), last movement $($movedAt.ToString("o")))")
        } else {
            $lagCount++
        }
    }
}

Write-Host ("  pairs: inventory={0} analytics={1}; pending/lag={2}; divergences={3}" -f `
    $stocks.Count, $analytics.Count, $lagCount, $divergences.Count)
foreach ($d in $divergences) { Write-Host "  DIVERGENCE $d" -ForegroundColor Red }
if ($divergences.Count -gt 0) {
    $failures.Add("stock parity: $($divergences.Count) unexplained divergence(s) between erp_inventory and Analytics")
}

Write-Host "=== 2. Legacy freeze: modulo_erp_db.inventory must stay silent ===" -ForegroundColor Cyan
$legacySchemaRaw = Invoke-Psql -Database $MainDb -Sql "SELECT to_regclass('inventory.""Warehouses""') IS NOT NULL;"
$legacySchemaPresent = (($legacySchemaRaw | Select-Object -First 1) -eq "t")
if ([string]::IsNullOrWhiteSpace($CutoverAt)) {
    Write-Host "  SKIPPED (-CutoverAt not provided)" -ForegroundColor Yellow
} elseif (-not $legacySchemaPresent) {
    # Fresh stack after Крок 3: the old schema is never created in the main DB.
    Write-Host "  SKIPPED — modulo_erp_db.inventory schema absent (fresh stack)" -ForegroundColor Yellow
} else {
    $legacyRaw = Invoke-Psql -Database $MainDb -Sql @"
SELECT 'Warehouses', count(*) FROM inventory."Warehouses" WHERE "CreatedAt" > '$cutoverSql'::timestamptz
UNION ALL
SELECT 'Stocks', count(*) FROM inventory."Stocks" WHERE "UpdatedAt" > '$cutoverSql'::timestamptz
UNION ALL
SELECT 'StockMovements', count(*) FROM inventory."StockMovements" WHERE "CreatedAt" > '$cutoverSql'::timestamptz
ORDER BY 1;
"@
    foreach ($r in Parse-Rows -Raw $legacyRaw -ColumnCount 2) {
        Write-Host ("  {0}: {1} new row(s) since cutover" -f $r[0], $r[1])
        if ([int]$r[1] -gt 0) {
            $failures.Add("legacy freeze: modulo_erp_db.inventory.$($r[0]) received $($r[1]) row(s) after $CutoverAt")
        }
    }
}

Write-Host "=== 3. Outbox lag: erp_inventory.inventory.""OutboxMessage"" ===" -ForegroundColor Cyan
$outboxRaw = Invoke-Psql -Database $InventoryDb -Sql @"
SELECT count(*), coalesce(min("EnqueueTime")::text, '-')
FROM inventory."OutboxMessage"
WHERE "EnqueueTime" < now() - interval '$LagSeconds seconds';
"@
foreach ($r in Parse-Rows -Raw $outboxRaw -ColumnCount 2) {
    $stale = [int]$r[0]
    Write-Host ("  un-dispatched older than {0}s: {1} (oldest: {2})" -f $LagSeconds, $stale, $r[1])
    if ($stale -gt 0) {
        $failures.Add("outbox lag: $stale un-dispatched message(s) older than $LagSeconds s in erp_inventory")
    }
}

if ($SkipRabbit) {
    Write-Host "=== 4. RabbitMQ: SKIPPED (-SkipRabbit) ===" -ForegroundColor Yellow
} else {
    Write-Host "=== 4. RabbitMQ queue depth / DLQ ===" -ForegroundColor Cyan
    try {
        $token = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("${RabbitUser}:${RabbitPass}"))
        $queues = Invoke-RestMethod -Uri "$RabbitManagementUri/api/queues" -Headers @{ Authorization = "Basic $token" } -TimeoutSec 10
        foreach ($q in $queues) {
            $depth = [int]$q.messages
            $consumers = [int]$q.consumers
            $isDlq = $q.name -match "(?i)(dlq|dead|error)"
            $marker = if ($isDlq) { "DLQ " } else { "" }
            Write-Host ("  {0}{1}: depth={2} consumers={3}" -f $marker, $q.name, $depth, $consumers)
            if ($isDlq -and $depth -gt 0) {
                $failures.Add("rabbitmq: DLQ queue '$($q.name)' holds $depth message(s)")
            }
            if ($q.name -like "erp-inventory-*" -and $consumers -eq 0 -and $depth -gt 0) {
                $failures.Add("rabbitmq: queue '$($q.name)' has messages but no consumer")
            }
        }
    } catch {
        $status = $null
        if ($_.Exception.Response -and $_.Exception.Response.StatusCode) {
            $status = [int]$_.Exception.Response.StatusCode
        }
        if ($status -eq 401) {
            $failures.Add("rabbitmq: management API rejected the credentials (401) at $RabbitManagementUri — export RABBITMQ_PASSWORD in the shell (the compose .env file is not read by this script) or pass -RabbitPass")
            Write-Host "  management API: 401 Unauthorized" -ForegroundColor Red
        } else {
            $failures.Add("rabbitmq: management API unreachable at $RabbitManagementUri ($_). Re-run with -SkipRabbit to ignore.")
            Write-Host "  management API unreachable: $_" -ForegroundColor Red
        }
    }
}

Write-Host ""
if ($failures.Count -eq 0) {
    Write-Host "RECONCILIATION OK" -ForegroundColor Green
    exit 0
}
Write-Host "RECONCILIATION FAILED:" -ForegroundColor Red
foreach ($f in $failures) { Write-Host "  - $f" -ForegroundColor Red }
exit 1
