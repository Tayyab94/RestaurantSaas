using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestaurantSaaS.Migrations.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class RemoveTaking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastResetOn",
                table: "NumberSequences");

            migrationBuilder.DropColumn(
                name: "Padding",
                table: "NumberSequences");

            migrationBuilder.DropColumn(
                name: "Prefix",
                table: "NumberSequences");

            migrationBuilder.DropColumn(
                name: "ResetPolicy",
                table: "NumberSequences");

            migrationBuilder.DropColumn(
                name: "Suffix",
                table: "NumberSequences");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "LastResetOn",
                table: "NumberSequences",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Padding",
                table: "NumberSequences",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Prefix",
                table: "NumberSequences",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "ResetPolicy",
                table: "NumberSequences",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Suffix",
                table: "NumberSequences",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);
        }
    }
}
