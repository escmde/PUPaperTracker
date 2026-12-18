using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PUPaperTracker.Migrations;

/// <inheritdoc />
public partial class _20261218091926_InitialSqlServerSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ArchivePapers",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Title = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Authors = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Year = table.Column<int>(type: "int", nullable: false),
                Abstract = table.Column<string>(type: "nvarchar(max)", nullable: true),
                FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ExtractedText = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ProposalId = table.Column<int>(type: "int", nullable: true),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ArchivePapers", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "EmailOtps",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                CodeHash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                PendingPasswordHash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                LastSentAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                FailedAttempts = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmailOtps", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Settings",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                TitleThreshold = table.Column<double>(type: "float", nullable: false),
                AbstractThreshold = table.Column<double>(type: "float", nullable: false),
                PdfThreshold = table.Column<double>(type: "float", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Settings", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Users",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                FullName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                IdNumber = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                PasswordHash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                MustChangePassword = table.Column<bool>(type: "bit", nullable: false),
                FailedLoginCount = table.Column<int>(type: "int", nullable: false),
                LockoutEnd = table.Column<DateTime>(type: "datetime2", nullable: true),
                PasswordResetTokenHash = table.Column<string>(type: "nvarchar(max)", nullable: true),
                PasswordResetExpires = table.Column<DateTime>(type: "datetime2", nullable: true),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                IsEmailVerified = table.Column<bool>(type: "bit", nullable: false),
                Role = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Users", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Proposals",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Title = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Abstract = table.Column<string>(type: "nvarchar(max)", nullable: true),
                FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ExtractedText = table.Column<string>(type: "nvarchar(max)", nullable: false),
                TitlePercent = table.Column<double>(type: "float", nullable: false),
                AbstractPercent = table.Column<double>(type: "float", nullable: false),
                PdfPercent = table.Column<double>(type: "float", nullable: false),
                FlagTitle = table.Column<bool>(type: "bit", nullable: false),
                FlagAbstract = table.Column<bool>(type: "bit", nullable: false),
                FlagPdf = table.Column<bool>(type: "bit", nullable: false),
                Status = table.Column<int>(type: "int", nullable: false),
                IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                FacultyComment = table.Column<string>(type: "nvarchar(max)", nullable: true),
                ExaminationFinding = table.Column<string>(type: "nvarchar(max)", nullable: true),
                SubmittedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                StudentId = table.Column<int>(type: "int", nullable: false),
                FacultyId = table.Column<int>(type: "int", nullable: false),
                AdviserStatus = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Proposals", x => x.Id);
                table.ForeignKey(
                    name: "FK_Proposals_Users_FacultyId",
                    column: x => x.FacultyId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Proposals_Users_StudentId",
                    column: x => x.StudentId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ProposalCoAuthors",
            columns: table => new
            {
                ProposalId = table.Column<int>(type: "int", nullable: false),
                UserId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProposalCoAuthors", x => new { x.ProposalId, x.UserId });
                table.ForeignKey(
                    name: "FK_ProposalCoAuthors_Proposals_ProposalId",
                    column: x => x.ProposalId,
                    principalTable: "Proposals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ProposalCoAuthors_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "ProposalNotifications",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                RecipientUserId = table.Column<int>(type: "int", nullable: false),
                ProposalId = table.Column<int>(type: "int", nullable: false),
                ProposalTitle = table.Column<string>(type: "nvarchar(max)", nullable: false),
                AdviserName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                UpdateText = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Remarks = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsRead = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProposalNotifications", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProposalNotifications_Proposals_ProposalId",
                    column: x => x.ProposalId,
                    principalTable: "Proposals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ProposalNotifications_Users_RecipientUserId",
                    column: x => x.RecipientUserId,
                    principalTable: "Users",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "SimilarityMatches",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ProposalId = table.Column<int>(type: "int", nullable: false),
                MatchedTitle = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Source = table.Column<string>(type: "nvarchar(max)", nullable: false),
                TitlePercent = table.Column<double>(type: "float", nullable: false),
                AbstractPercent = table.Column<double>(type: "float", nullable: false),
                PdfPercent = table.Column<double>(type: "float", nullable: false),
                TitleFlagged = table.Column<bool>(type: "bit", nullable: false),
                AbstractFlagged = table.Column<bool>(type: "bit", nullable: false),
                PdfFlagged = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SimilarityMatches", x => x.Id);
                table.ForeignKey(
                    name: "FK_SimilarityMatches_Proposals_ProposalId",
                    column: x => x.ProposalId,
                    principalTable: "Proposals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ArchivePapers_IsDeleted_ProposalId",
            table: "ArchivePapers",
            columns: new[] { "IsDeleted", "ProposalId" });

        migrationBuilder.CreateIndex(
            name: "IX_EmailOtps_Email",
            table: "EmailOtps",
            column: "Email",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProposalCoAuthors_UserId",
            table: "ProposalCoAuthors",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_ProposalNotifications_ProposalId",
            table: "ProposalNotifications",
            column: "ProposalId");

        migrationBuilder.CreateIndex(
            name: "IX_ProposalNotifications_RecipientUserId_IsRead_CreatedAt",
            table: "ProposalNotifications",
            columns: new[] { "RecipientUserId", "IsRead", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_Proposals_FacultyId_AdviserStatus_SubmittedAt",
            table: "Proposals",
            columns: new[] { "FacultyId", "AdviserStatus", "SubmittedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_Proposals_StudentId_SubmittedAt",
            table: "Proposals",
            columns: new[] { "StudentId", "SubmittedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_SimilarityMatches_ProposalId",
            table: "SimilarityMatches",
            column: "ProposalId");

        migrationBuilder.CreateIndex(
            name: "IX_Users_Email",
            table: "Users",
            column: "Email",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Users_IdNumber",
            table: "Users",
            column: "IdNumber",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ArchivePapers");

        migrationBuilder.DropTable(
            name: "EmailOtps");

        migrationBuilder.DropTable(
            name: "ProposalCoAuthors");

        migrationBuilder.DropTable(
            name: "ProposalNotifications");

        migrationBuilder.DropTable(
            name: "Settings");

        migrationBuilder.DropTable(
            name: "SimilarityMatches");

        migrationBuilder.DropTable(
            name: "Proposals");

        migrationBuilder.DropTable(
            name: "Users");
    }
}
