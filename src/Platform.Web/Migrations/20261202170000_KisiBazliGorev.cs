using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Web.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// Görevi kişilere bölme: her atamaya kişiye özel görev (Note), kişinin kendi durumu (Status)
    /// ve bitirme zamanı (CompletedAt) eklenir. Mevcut atamaların durumu görevin durumundan doldurulur.
    /// </summary>
    public partial class KisiBazliGorev : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CompletedAt",
                table: "TaskAssignments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Note",
                table: "TaskAssignments",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "TaskAssignments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Mevcut veriler: görev Devam Ediyor ise kişiler de Devam Ediyor (1);
            // görev Onay Bekliyor (3) veya Tamamlandı (2) ise kişiler payını bitirmiş (2) sayılır.
            migrationBuilder.Sql(@"
UPDATE a SET
    a.Status = CASE WHEN t.Status = 1 THEN 1 WHEN t.Status IN (2, 3) THEN 2 ELSE 0 END,
    a.CompletedAt = CASE WHEN t.Status IN (2, 3) THEN COALESCE(t.CompletedAt, SYSUTCDATETIME()) ELSE NULL END
FROM TaskAssignments a
INNER JOIN Tasks t ON t.Id = a.TaskId;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompletedAt",
                table: "TaskAssignments");

            migrationBuilder.DropColumn(
                name: "Note",
                table: "TaskAssignments");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "TaskAssignments");
        }
    }
}
