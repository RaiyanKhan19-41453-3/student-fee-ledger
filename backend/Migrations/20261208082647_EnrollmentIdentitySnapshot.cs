using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ledger.Migrations
{
    /// <inheritdoc />
    public partial class EnrollmentIdentitySnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Nullable first, backfill from the Students master row, then enforce.
            migrationBuilder.AddColumn<string>(
                name: "Mobile",
                table: "Enrollments",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StudentName",
                table: "Enrollments",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "Enrollments" e
                SET "StudentName" = s."Name", "Mobile" = s."Mobile"
                FROM "Students" s
                WHERE s."Id" = e."StudentId";
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Mobile",
                table: "Enrollments",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "StudentName",
                table: "Enrollments",
                type: "character varying(150)",
                maxLength: 150,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(150)",
                oldMaxLength: 150,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Mobile", table: "Enrollments");
            migrationBuilder.DropColumn(name: "StudentName", table: "Enrollments");
        }
    }
}
