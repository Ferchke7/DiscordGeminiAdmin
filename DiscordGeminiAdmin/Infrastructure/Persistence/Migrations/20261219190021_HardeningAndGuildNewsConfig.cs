using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiscordGeminiAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardeningAndGuildNewsConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "last_moderated_at",
                table: "guild_profiles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "news_channel_id",
                table: "guild_profiles",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_moderation_cases_guild_id_member_id_opened_at",
                table: "moderation_cases",
                columns: new[] { "guild_id", "member_id", "opened_at" });

            migrationBuilder.CreateIndex(
                name: "ix_knowledge_chunks_document_id",
                table: "knowledge_chunks",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_knowledge_chunks_guild_id_document_id",
                table: "knowledge_chunks",
                columns: new[] { "guild_id", "document_id" });

            migrationBuilder.CreateIndex(
                name: "ix_buffered_messages_created_at",
                table: "buffered_messages",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_buffered_messages_guild_id_author_id_created_at",
                table: "buffered_messages",
                columns: new[] { "guild_id", "author_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_buffered_messages_guild_id_channel_id_created_at",
                table: "buffered_messages",
                columns: new[] { "guild_id", "channel_id", "created_at" });

            // Очищаем возможные осиротевшие чанки перед навешиванием каскадного внешнего ключа
            migrationBuilder.Sql(
                "DELETE FROM knowledge_chunks kc WHERE NOT EXISTS (SELECT 1 FROM knowledge_documents kd WHERE kd.id = kc.document_id);");

            migrationBuilder.AddForeignKey(
                name: "fk_knowledge_chunks_knowledge_documents_document_id",
                table: "knowledge_chunks",
                column: "document_id",
                principalTable: "knowledge_documents",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_knowledge_chunks_knowledge_documents_document_id",
                table: "knowledge_chunks");

            migrationBuilder.DropIndex(
                name: "ix_moderation_cases_guild_id_member_id_opened_at",
                table: "moderation_cases");

            migrationBuilder.DropIndex(
                name: "ix_knowledge_chunks_document_id",
                table: "knowledge_chunks");

            migrationBuilder.DropIndex(
                name: "ix_knowledge_chunks_guild_id_document_id",
                table: "knowledge_chunks");

            migrationBuilder.DropIndex(
                name: "ix_buffered_messages_created_at",
                table: "buffered_messages");

            migrationBuilder.DropIndex(
                name: "ix_buffered_messages_guild_id_author_id_created_at",
                table: "buffered_messages");

            migrationBuilder.DropIndex(
                name: "ix_buffered_messages_guild_id_channel_id_created_at",
                table: "buffered_messages");

            migrationBuilder.DropColumn(
                name: "last_moderated_at",
                table: "guild_profiles");

            migrationBuilder.DropColumn(
                name: "news_channel_id",
                table: "guild_profiles");
        }
    }
}
