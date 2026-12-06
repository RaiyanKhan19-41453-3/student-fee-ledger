using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ledger.Migrations
{
    /// <inheritdoc />
    public partial class StudentsTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. New master table for people.
            migrationBuilder.CreateTable(
                name: "Students",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Mobile = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Students", x => x.Id);
                });

            // 2. Add the FK column as nullable so existing rows can be backfilled.
            migrationBuilder.AddColumn<string>(
                name: "StudentId",
                table: "Enrollments",
                type: "text",
                nullable: true);

            // 3. One Student per distinct mobile number, keeping the newest name.
            migrationBuilder.Sql("""
                INSERT INTO "Students" ("Id", "Name", "Mobile", "CreatedAt")
                SELECT DISTINCT ON ("Mobile")
                       'st_' || substr(md5("Mobile"), 1, 20),
                       "StudentName", "Mobile", "CreatedAt"
                FROM "Enrollments"
                ORDER BY "Mobile", "CreatedAt" DESC;
                """);

            migrationBuilder.Sql("""
                UPDATE "Enrollments" e
                SET "StudentId" = s."Id"
                FROM "Students" s
                WHERE s."Mobile" = e."Mobile";
                """);

            // 4. Every enrollment now points at a student.
            migrationBuilder.AlterColumn<string>(
                name: "StudentId",
                table: "Enrollments",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            // 5. Remove the duplicated identity columns.
            migrationBuilder.DropIndex(name: "IX_Enrollments_Mobile", table: "Enrollments");
            migrationBuilder.DropIndex(name: "IX_Enrollments_StudentName", table: "Enrollments");
            migrationBuilder.DropColumn(name: "Mobile", table: "Enrollments");
            migrationBuilder.DropColumn(name: "StudentName", table: "Enrollments");

            migrationBuilder.CreateIndex(
                name: "IX_Enrollments_StudentId",
                table: "Enrollments",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_EnrollmentCourses_CourseId",
                table: "EnrollmentCourses",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_Students_Mobile",
                table: "Students",
                column: "Mobile",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Students_Name",
                table: "Students",
                column: "Name");

            migrationBuilder.AddForeignKey(
                name: "FK_EnrollmentCourses_Courses_CourseId",
                table: "EnrollmentCourses",
                column: "CourseId",
                principalTable: "Courses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Enrollments_Students_StudentId",
                table: "Enrollments",
                column: "StudentId",
                principalTable: "Students",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EnrollmentCourses_Courses_CourseId",
                table: "EnrollmentCourses");

            migrationBuilder.DropForeignKey(
                name: "FK_Enrollments_Students_StudentId",
                table: "Enrollments");

            migrationBuilder.DropIndex(name: "IX_Enrollments_StudentId", table: "Enrollments");
            migrationBuilder.DropIndex(name: "IX_EnrollmentCourses_CourseId", table: "EnrollmentCourses");
            migrationBuilder.DropIndex(name: "IX_Students_Mobile", table: "Students");
            migrationBuilder.DropIndex(name: "IX_Students_Name", table: "Students");

            migrationBuilder.AddColumn<string>(
                name: "StudentName",
                table: "Enrollments",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Mobile",
                table: "Enrollments",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "Enrollments" e
                SET "StudentName" = s."Name", "Mobile" = s."Mobile"
                FROM "Students" s
                WHERE s."Id" = e."StudentId";
                """);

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

            migrationBuilder.DropTable(name: "Students");

            migrationBuilder.DropColumn(name: "StudentId", table: "Enrollments");

            migrationBuilder.CreateIndex(
                name: "IX_Enrollments_Mobile",
                table: "Enrollments",
                column: "Mobile");

            migrationBuilder.CreateIndex(
                name: "IX_Enrollments_StudentName",
                table: "Enrollments",
                column: "StudentName");
        }
    }
}
