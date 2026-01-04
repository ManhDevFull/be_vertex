using Dapper;
using Microsoft.Extensions.Options;
using Npgsql;
using NotifyService.Models;
using NotifyService.Options;

namespace NotifyService.Repositories;

public class NotifyRepository : INotifyRepository
{
    private readonly string _connectionString;

    public NotifyRepository(IOptions<PostgresOptions> options)
    {
        _connectionString = options.Value.ConnectionString;
    }

    public async Task EnsureTableAsync()
    {
        // Tao bang notify neu chua co de worker insert duoc ngay
        const string createSql = """
        CREATE TABLE IF NOT EXISTS notify
        (
            id SERIAL PRIMARY KEY,
            order_id INTEGER NOT NULL,
            title TEXT NOT NULL,
            content TEXT NOT NULL,
            status_order TEXT NOT NULL DEFAULT '',
            status_pay TEXT NOT NULL DEFAULT '',
            payment_method TEXT NOT NULL DEFAULT '',
            items INTEGER NOT NULL DEFAULT 0,
            order_token TEXT NOT NULL DEFAULT '',
            is_read BOOLEAN NOT NULL DEFAULT FALSE,
            create_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );
        """;

        // Bo sung cot va chuan hoa kieu du lieu neu bang cu chua khop schema
        const string alterSql = """
        ALTER TABLE IF EXISTS notify
        ADD COLUMN IF NOT EXISTS order_id INTEGER NOT NULL DEFAULT 0,
        ADD COLUMN IF NOT EXISTS title TEXT NOT NULL DEFAULT '',
        ADD COLUMN IF NOT EXISTS content TEXT NOT NULL DEFAULT '',
        ADD COLUMN IF NOT EXISTS status_order TEXT NOT NULL DEFAULT '',
        ADD COLUMN IF NOT EXISTS status_pay TEXT NOT NULL DEFAULT '',
        ADD COLUMN IF NOT EXISTS payment_method TEXT NOT NULL DEFAULT '',
        ADD COLUMN IF NOT EXISTS items INTEGER NOT NULL DEFAULT 0,
        ADD COLUMN IF NOT EXISTS order_token TEXT NOT NULL DEFAULT '',
        ADD COLUMN IF NOT EXISTS is_read BOOLEAN NOT NULL DEFAULT FALSE,
        ADD COLUMN IF NOT EXISTS create_at TIMESTAMPTZ NOT NULL DEFAULT NOW();

        ALTER TABLE IF EXISTS notify
        ALTER COLUMN order_id TYPE INTEGER USING order_id::integer,
        ALTER COLUMN title DROP DEFAULT,
        ALTER COLUMN content DROP DEFAULT,
        ALTER COLUMN status_order DROP DEFAULT,
        ALTER COLUMN status_pay DROP DEFAULT,
        ALTER COLUMN payment_method DROP DEFAULT,
        ALTER COLUMN items DROP DEFAULT,
        ALTER COLUMN order_token DROP DEFAULT,
        ALTER COLUMN is_read SET DEFAULT FALSE,
        ALTER COLUMN create_at SET DEFAULT NOW();
        """;

        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.ExecuteAsync(createSql);
        await connection.ExecuteAsync(alterSql);
    }

    public async Task<int> InsertNotificationAsync(NotificationRecord record)
    {
        const string sql = """
        INSERT INTO notify (order_id, title, content, status_order, status_pay, payment_method, items, order_token, is_read, create_at)
        VALUES (@OrderId, @Title, @Content, @StatusOrder, @StatusPay, @PaymentMethod, @Items, @OrderToken, @IsRead, @CreatedAt)
        RETURNING id;
        """;

        await using var connection = new NpgsqlConnection(_connectionString);
        var id = await connection.ExecuteScalarAsync<int>(sql, record);
        return id;
    }

    public async Task<IReadOnlyList<NotificationRecord>> GetPagedAsync(int skip, int take)
    {
        const string sql = """
        SELECT 
            id,
            order_id AS OrderId,
            title,
            content,
            status_order AS StatusOrder,
            status_pay AS StatusPay,
            payment_method AS PaymentMethod,
            items AS Items,
            order_token AS OrderToken,
            is_read AS IsRead,
            create_at AS CreatedAt
        FROM notify
        ORDER BY create_at DESC, id DESC
        OFFSET @Skip LIMIT @Take;
        """;

        await using var connection = new NpgsqlConnection(_connectionString);
        var rows = await connection.QueryAsync<NotificationRecord>(sql, new { Skip = skip, Take = take });
        return rows.ToList();
    }
}
