using System.Security.Cryptography;
using Hangfire.PostgreSql;
using Npgsql;
using Preppa.Api.Deadlines;

namespace Preppa.Api.Cli;

/// <summary>
/// The role production's API may log in as instead of the tables' owner, who is a superuser (docs/deploy/DEPLOY.md,
/// "Cheklangan baza roli"). It reads and writes rows and refreshes the stats view; it creates, alters and drops nothing
/// and does not reach the server's files or programs. <c>migrate</c> creates and updates it at every deploy.
/// </summary>
public static class AppDatabaseRole
{
    public const string Name = "preppa_app";

    private const string Schemas = "public, " + Jobs.Schema;

    /// <summary>
    /// The default privileges cover the tables of later migrations (this owner's). Two exceptions to "every table": the
    /// migrations history is only read, and only its owner or a role with MAINTAIN may refresh a materialized view.
    /// </summary>
    private const string GrantSql = $"""
        GRANT USAGE ON SCHEMA {Schemas} TO {Name};
        GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA {Schemas} TO {Name};
        GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA {Schemas} TO {Name};
        ALTER DEFAULT PRIVILEGES IN SCHEMA {Schemas} GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {Name};
        ALTER DEFAULT PRIVILEGES IN SCHEMA {Schemas} GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO {Name};
        REVOKE INSERT, UPDATE, DELETE ON "__EFMigrationsHistory" FROM {Name};
        DO $$
        DECLARE
            stats regclass;
        BEGIN
            FOR stats IN SELECT oid FROM pg_class WHERE relkind = 'm' AND relnamespace = 'public'::regnamespace LOOP
                EXECUTE format('GRANT MAINTAIN ON %s TO {Name}', stats);
            END LOOP;
        END $$;
        """;

    /// <summary>
    /// The password also goes into the API's connection string (deploy/prod/docker-compose.yml), where a quote or a
    /// semicolon would end it.
    /// </summary>
    public static bool IsPassword(string value) => value.Length >= 16 && value.All(char.IsAsciiLetterOrDigit);

    /// <summary>Run as the owner, after the migrations; every run brings the role up to date.</summary>
    public static async Task CreateOrUpdateAsync(NpgsqlDataSource owner, string password, CancellationToken cancellationToken)
    {
        await using var connection = await owner.OpenConnectionAsync(cancellationToken);

        // Hangfire creates or upgrades its tables when it starts, which this role could not.
        PostgreSqlObjectsInstaller.Install(connection, Jobs.Schema);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var sql = $"""
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '{Name}') THEN
                    CREATE ROLE {Name};
                END IF;
            END $$;
            ALTER ROLE {Name} LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD '{Verifier(password)}';
            {GrantSql}
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>The password as PostgreSQL keeps it (RFC 5803). Made here, so that no statement, and no log, has the password.</summary>
    private static string Verifier(string password)
    {
        const int iterations = 4096;
        var salt = RandomNumberGenerator.GetBytes(16);
        var salted = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, SHA256.HashSizeInBytes);
        var storedKey = SHA256.HashData(HMACSHA256.HashData(salted, "Client Key"u8));
        var serverKey = HMACSHA256.HashData(salted, "Server Key"u8);
        return $"SCRAM-SHA-256${iterations}:{Convert.ToBase64String(salt)}${Convert.ToBase64String(storedKey)}:{Convert.ToBase64String(serverKey)}";
    }
}
