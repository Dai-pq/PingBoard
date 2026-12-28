using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PingBoard.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "alert_channels",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    encrypted_config = table.Column<string>(type: "text", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alert_channels", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "monitor_endpoints",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    encrypted_headers = table.Column<string>(type: "text", nullable: true),
                    request_body = table.Column<string>(type: "text", nullable: true),
                    follow_redirects = table.Column<bool>(type: "boolean", nullable: false),
                    ignore_tls_errors = table.Column<bool>(type: "boolean", nullable: false),
                    interval_seconds = table.Column<int>(type: "integer", nullable: false),
                    retry_interval_seconds = table.Column<int>(type: "integer", nullable: false),
                    timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    expected_status_codes = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    latency_threshold_ms = table.Column<int>(type: "integer", nullable: true),
                    failure_threshold = table.Column<int>(type: "integer", nullable: false),
                    success_threshold = table.Column<int>(type: "integer", nullable: false),
                    degraded_threshold = table.Column<int>(type: "integer", nullable: false),
                    is_paused = table.Column<bool>(type: "boolean", nullable: false),
                    is_public = table.Column<bool>(type: "boolean", nullable: false),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_monitor_endpoints", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "system_states",
                columns: table => new
                {
                    key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    value = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_system_states", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    password_hash = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    must_change_password = table.Column<bool>(type: "boolean", nullable: false),
                    failed_login_count = table.Column<int>(type: "integer", nullable: false),
                    lockout_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "check_results",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    monitor_endpoint_id = table.Column<Guid>(type: "uuid", nullable: false),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    is_success = table.Column<bool>(type: "boolean", nullable: false),
                    status_code = table.Column<int>(type: "integer", nullable: true),
                    latency_ms = table.Column<int>(type: "integer", nullable: false),
                    error_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    error_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_check_results", x => x.id);
                    table.ForeignKey(
                        name: "fk_check_results_monitor_endpoints_monitor_endpoint_id",
                        column: x => x.monitor_endpoint_id,
                        principalTable: "monitor_endpoints",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "hourly_stats",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    monitor_endpoint_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hour_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    total_count = table.Column<int>(type: "integer", nullable: false),
                    failed_count = table.Column<int>(type: "integer", nullable: false),
                    degraded_count = table.Column<int>(type: "integer", nullable: false),
                    sum_latency_ms = table.Column<long>(type: "bigint", nullable: false),
                    avg_latency_ms = table.Column<double>(type: "double precision", nullable: false),
                    p95_latency_ms = table.Column<double>(type: "double precision", nullable: false),
                    latency_buckets = table.Column<int[]>(type: "integer[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_hourly_stats", x => x.id);
                    table.ForeignKey(
                        name: "fk_hourly_stats_monitor_endpoints_monitor_endpoint_id",
                        column: x => x.monitor_endpoint_id,
                        principalTable: "monitor_endpoints",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "incidents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    monitor_endpoint_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    cause = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_incidents", x => x.id);
                    table.ForeignKey(
                        name: "fk_incidents_monitor_endpoints_monitor_endpoint_id",
                        column: x => x.monitor_endpoint_id,
                        principalTable: "monitor_endpoints",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "monitor_endpoint_channels",
                columns: table => new
                {
                    monitor_endpoint_id = table.Column<Guid>(type: "uuid", nullable: false),
                    alert_channel_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_monitor_endpoint_channels", x => new { x.monitor_endpoint_id, x.alert_channel_id });
                    table.ForeignKey(
                        name: "fk_monitor_endpoint_channels_alert_channels_alert_channel_id",
                        column: x => x.alert_channel_id,
                        principalTable: "alert_channels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_monitor_endpoint_channels_monitor_endpoints_monitor_endpoin",
                        column: x => x.monitor_endpoint_id,
                        principalTable: "monitor_endpoints",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "monitor_runtimes",
                columns: table => new
                {
                    monitor_endpoint_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    consecutive_failures = table.Column<int>(type: "integer", nullable: false),
                    consecutive_successes = table.Column<int>(type: "integer", nullable: false),
                    consecutive_slow_checks = table.Column<int>(type: "integer", nullable: false),
                    last_checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_latency_ms = table.Column<int>(type: "integer", nullable: true),
                    last_status_code = table.Column<int>(type: "integer", nullable: true),
                    last_error_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ssl_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ssl_is_valid = table.Column<bool>(type: "boolean", nullable: true),
                    last_ssl_alert_days = table.Column<int>(type: "integer", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_monitor_runtimes", x => x.monitor_endpoint_id);
                    table.ForeignKey(
                        name: "fk_monitor_runtimes_monitor_endpoints_monitor_endpoint_id",
                        column: x => x.monitor_endpoint_id,
                        principalTable: "monitor_endpoints",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    monitor_endpoint_id = table.Column<Guid>(type: "uuid", nullable: true),
                    incident_id = table.Column<Guid>(type: "uuid", nullable: true),
                    alert_channel_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_retry_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    last_error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notifications", x => x.id);
                    table.ForeignKey(
                        name: "fk_notifications_alert_channels_alert_channel_id",
                        column: x => x.alert_channel_id,
                        principalTable: "alert_channels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_notifications_incidents_incident_id",
                        column: x => x.incident_id,
                        principalTable: "incidents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_notifications_monitor_endpoints_monitor_endpoint_id",
                        column: x => x.monitor_endpoint_id,
                        principalTable: "monitor_endpoints",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_check_results_checked_at_id",
                table: "check_results",
                columns: new[] { "checked_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_check_results_monitor_endpoint_id_checked_at",
                table: "check_results",
                columns: new[] { "monitor_endpoint_id", "checked_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_hourly_stats_monitor_endpoint_id_hour_utc",
                table: "hourly_stats",
                columns: new[] { "monitor_endpoint_id", "hour_utc" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_incidents_monitor_endpoint_id",
                table: "incidents",
                column: "monitor_endpoint_id",
                unique: true,
                filter: "resolved_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_monitor_endpoint_channels_alert_channel_id",
                table: "monitor_endpoint_channels",
                column: "alert_channel_id");

            migrationBuilder.CreateIndex(
                name: "ix_monitor_endpoints_is_deleted_is_paused",
                table: "monitor_endpoints",
                columns: new[] { "is_deleted", "is_paused" });

            migrationBuilder.CreateIndex(
                name: "ix_monitor_endpoints_is_public",
                table: "monitor_endpoints",
                column: "is_public",
                filter: "is_public = true AND is_deleted = false");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_alert_channel_id_monitor_endpoint_id_created_",
                table: "notifications",
                columns: new[] { "alert_channel_id", "monitor_endpoint_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_incident_id",
                table: "notifications",
                column: "incident_id");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_monitor_endpoint_id",
                table: "notifications",
                column: "monitor_endpoint_id");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_status_next_retry_at",
                table: "notifications",
                columns: new[] { "status", "next_retry_at" });

            migrationBuilder.CreateIndex(
                name: "ix_users_email",
                table: "users",
                column: "email",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "check_results");

            migrationBuilder.DropTable(
                name: "hourly_stats");

            migrationBuilder.DropTable(
                name: "monitor_endpoint_channels");

            migrationBuilder.DropTable(
                name: "monitor_runtimes");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "system_states");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "alert_channels");

            migrationBuilder.DropTable(
                name: "incidents");

            migrationBuilder.DropTable(
                name: "monitor_endpoints");
        }
    }
}
