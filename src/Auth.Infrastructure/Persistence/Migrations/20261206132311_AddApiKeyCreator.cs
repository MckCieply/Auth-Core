using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Auth.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddApiKeyCreator : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                table: "ApiKeys",
                type: "uuid",
                nullable: true);

            // Rows of 0.5.0 were all made by the operator: they get 'cli'. The default goes again at once, so that every new row names its own.
            migrationBuilder.AddColumn<string>(
                name: "CreatedVia",
                table: "ApiKeys",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "cli");
            migrationBuilder.Sql("ALTER TABLE \"ApiKeys\" ALTER COLUMN \"CreatedVia\" DROP DEFAULT;");

            migrationBuilder.CreateIndex(
                name: "IX_ApiKeys_CreatedBy",
                table: "ApiKeys",
                column: "CreatedBy");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ApiKeys_CreatedVia",
                table: "ApiKeys",
                sql: "\"CreatedVia\" IN ('cli', 'api')");

            migrationBuilder.AddForeignKey(
                name: "FK_ApiKeys_AspNetUsers_CreatedBy",
                table: "ApiKeys",
                column: "CreatedBy",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ApiKeys_AspNetUsers_CreatedBy",
                table: "ApiKeys");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ApiKeys_CreatedVia",
                table: "ApiKeys");

            migrationBuilder.DropIndex(
                name: "IX_ApiKeys_CreatedBy",
                table: "ApiKeys");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "ApiKeys");

            migrationBuilder.DropColumn(
                name: "CreatedVia",
                table: "ApiKeys");
        }
    }
}
