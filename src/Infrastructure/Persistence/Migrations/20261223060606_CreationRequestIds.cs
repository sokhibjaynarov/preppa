using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Preppa.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CreationRequestIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "client_request_id",
                table: "dishes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "client_request_id",
                table: "dish_sets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "client_request_id",
                table: "cooks",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_dishes_cook_id_client_request_id",
                table: "dishes",
                columns: new[] { "cook_id", "client_request_id" },
                unique: true,
                filter: "client_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_dish_sets_cook_id_client_request_id",
                table: "dish_sets",
                columns: new[] { "cook_id", "client_request_id" },
                unique: true,
                filter: "client_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cooks_client_request_id",
                table: "cooks",
                column: "client_request_id",
                unique: true,
                filter: "client_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_addresses_cook_id",
                table: "addresses",
                column: "cook_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_dishes_cook_id_client_request_id",
                table: "dishes");

            migrationBuilder.DropIndex(
                name: "ix_dish_sets_cook_id_client_request_id",
                table: "dish_sets");

            migrationBuilder.DropIndex(
                name: "ix_cooks_client_request_id",
                table: "cooks");

            migrationBuilder.DropIndex(
                name: "ix_addresses_cook_id",
                table: "addresses");

            migrationBuilder.DropColumn(
                name: "client_request_id",
                table: "dishes");

            migrationBuilder.DropColumn(
                name: "client_request_id",
                table: "dish_sets");

            migrationBuilder.DropColumn(
                name: "client_request_id",
                table: "cooks");
        }
    }
}
