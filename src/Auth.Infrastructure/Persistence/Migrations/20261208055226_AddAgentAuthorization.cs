using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Auth.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAgentAuthorization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "ClientId",
                table: "OpenIddictApplications",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "AgentClientHostBlocks",
                columns: table => new
                {
                    Host = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    BlockedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentClientHostBlocks", x => x.Host);
                });

            migrationBuilder.CreateTable(
                name: "AgentClients",
                columns: table => new
                {
                    ApplicationId = table.Column<string>(type: "text", nullable: false),
                    ClientId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ClientUri = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    RegisteredFrom = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RegisteredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    MetadataExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastUsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    BlockedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentClients", x => x.ApplicationId);
                    table.CheckConstraint("CK_AgentClients_Method", "\"Method\" IN ('metadata_document', 'dynamic', 'operator')");
                    table.ForeignKey(
                        name: "FK_AgentClients_OpenIddictApplications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "OpenIddictApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AgentGrants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorizationId = table.Column<string>(type: "text", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                    MembershipJoinedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ApplicationId = table.Column<string>(type: "text", nullable: false),
                    Resource = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Permissions = table.Column<string[]>(type: "text[]", nullable: false),
                    SecurityStamp = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RefreshExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FirstUsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastUsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RevokedReason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentGrants", x => x.Id);
                    table.CheckConstraint("CK_AgentGrants_RevokedReason", "\"RevokedReason\" IS NULL OR \"RevokedReason\" IN ('person', 'admin', 'client_blocked', 'replaced', 'membership_ended', 'expired', 'idle', 'ended')");
                    table.ForeignKey(
                        name: "FK_AgentGrants_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AgentGrants_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AgentGrants_OpenIddictApplications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "OpenIddictApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgentGrants_OpenIddictAuthorizations_AuthorizationId",
                        column: x => x.AuthorizationId,
                        principalTable: "OpenIddictAuthorizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PendingAgentRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HandleHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    BindingHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    CookieLabel = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    ApplicationId = table.Column<string>(type: "text", nullable: false),
                    Parameters = table.Column<string>(type: "jsonb", nullable: false),
                    Resource = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    RequestedPermissions = table.Column<string[]>(type: "text[]", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Decision = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: true),
                    ApprovedPermissions = table.Column<string[]>(type: "text[]", nullable: true),
                    TicketHash = table.Column<byte[]>(type: "bytea", nullable: true),
                    TicketExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PendingAgentRequests", x => x.Id);
                    table.CheckConstraint("CK_PendingAgentRequests_Decision", "\"Decision\" IS NULL OR \"Decision\" IN ('approved', 'denied')");
                    table.ForeignKey(
                        name: "FK_PendingAgentRequests_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PendingAgentRequests_OpenIddictApplications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "OpenIddictApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgentClients_ClientId",
                table: "AgentClients",
                column: "ClientId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentClients_RegisteredFrom",
                table: "AgentClients",
                column: "RegisteredFrom",
                filter: "\"RegisteredFrom\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AgentGrants_ApplicationId",
                table: "AgentGrants",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_AgentGrants_AuthorizationId",
                table: "AgentGrants",
                column: "AuthorizationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentGrants_CompanyId",
                table: "AgentGrants",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_AgentGrants_UserId_CompanyId_ApplicationId_Resource",
                table: "AgentGrants",
                columns: new[] { "UserId", "CompanyId", "ApplicationId", "Resource" },
                unique: true,
                filter: "\"RevokedAt\" IS NULL AND \"FirstUsedAt\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PendingAgentRequests_ApplicationId",
                table: "PendingAgentRequests",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_PendingAgentRequests_CookieLabel",
                table: "PendingAgentRequests",
                column: "CookieLabel");

            migrationBuilder.CreateIndex(
                name: "IX_PendingAgentRequests_ExpiresAt",
                table: "PendingAgentRequests",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_PendingAgentRequests_HandleHash",
                table: "PendingAgentRequests",
                column: "HandleHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PendingAgentRequests_TicketHash",
                table: "PendingAgentRequests",
                column: "TicketHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PendingAgentRequests_UserId",
                table: "PendingAgentRequests",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgentClientHostBlocks");

            migrationBuilder.DropTable(
                name: "AgentClients");

            migrationBuilder.DropTable(
                name: "AgentGrants");

            migrationBuilder.DropTable(
                name: "PendingAgentRequests");

            migrationBuilder.AlterColumn<string>(
                name: "ClientId",
                table: "OpenIddictApplications",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(512)",
                oldMaxLength: 512,
                oldNullable: true);
        }
    }
}
