using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CoachCatalogChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CoachId",
                table: "FoodUnits",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReplacesUnitId",
                table: "FoodUnits",
                type: "uniqueidentifier",
                nullable: true);

            // The units of a coach's custom food belong to that coach, like the food (P28).
            migrationBuilder.DeferredSql("""
                UPDATE unit SET CoachId = food.CoachId
                FROM FoodUnits AS unit JOIN FoodItems AS food ON food.Id = unit.FoodItemId
                WHERE food.CoachId IS NOT NULL
                """);

            migrationBuilder.CreateTable(
                name: "ExerciseChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExerciseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Changed = table.Column<int>(type: "int", nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    NameAr = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    ExerciseCategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    MediaId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    YouTubeUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    VideoMediaId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: true),
                    Difficulty = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    PrimaryMuscleGroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    InstructionsEn = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    InstructionsAr = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CoachingCuesEn = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CoachingCuesAr = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CommonMistakesEn = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CommonMistakesAr = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExerciseChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExerciseChanges_Coaches_CoachId",
                        column: x => x.CoachId,
                        principalTable: "Coaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExerciseChanges_ExerciseCategories_ExerciseCategoryId",
                        column: x => x.ExerciseCategoryId,
                        principalTable: "ExerciseCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExerciseChanges_Exercises_ExerciseId",
                        column: x => x.ExerciseId,
                        principalTable: "Exercises",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExerciseChanges_Media_MediaId",
                        column: x => x.MediaId,
                        principalTable: "Media",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ExerciseChanges_Media_VideoMediaId",
                        column: x => x.VideoMediaId,
                        principalTable: "Media",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExerciseChanges_MuscleGroups_PrimaryMuscleGroupId",
                        column: x => x.PrimaryMuscleGroupId,
                        principalTable: "MuscleGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FoodItemChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FoodItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Changed = table.Column<int>(type: "int", nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    NameAr = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    FoodCategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BaseUnit = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    PieceNameEn = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    PieceNameAr = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ServingSize = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    CaloriesPer100 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    ProteinPer100 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    CarbohydratesPer100 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    FatPer100 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    FiberPer100 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    SugarPer100 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    SodiumMgPer100 = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    MediaId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodItemChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FoodItemChanges_Coaches_CoachId",
                        column: x => x.CoachId,
                        principalTable: "Coaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FoodItemChanges_FoodCategories_FoodCategoryId",
                        column: x => x.FoodCategoryId,
                        principalTable: "FoodCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FoodItemChanges_FoodItems_FoodItemId",
                        column: x => x.FoodItemId,
                        principalTable: "FoodItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FoodItemChanges_Media_MediaId",
                        column: x => x.MediaId,
                        principalTable: "Media",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ExerciseChangeEquipment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExerciseChangeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EquipmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExerciseChangeEquipment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExerciseChangeEquipment_Equipment_EquipmentId",
                        column: x => x.EquipmentId,
                        principalTable: "Equipment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExerciseChangeEquipment_ExerciseChanges_ExerciseChangeId",
                        column: x => x.ExerciseChangeId,
                        principalTable: "ExerciseChanges",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExerciseChangeMuscles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExerciseChangeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MuscleGroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExerciseChangeMuscles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExerciseChangeMuscles_ExerciseChanges_ExerciseChangeId",
                        column: x => x.ExerciseChangeId,
                        principalTable: "ExerciseChanges",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ExerciseChangeMuscles_MuscleGroups_MuscleGroupId",
                        column: x => x.MuscleGroupId,
                        principalTable: "MuscleGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FoodUnits_CoachId_ReplacesUnitId",
                table: "FoodUnits",
                columns: new[] { "CoachId", "ReplacesUnitId" },
                unique: true,
                filter: "[ReplacesUnitId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FoodUnits_ReplacesUnitId",
                table: "FoodUnits",
                column: "ReplacesUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseChangeEquipment_EquipmentId",
                table: "ExerciseChangeEquipment",
                column: "EquipmentId");

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseChangeEquipment_ExerciseChangeId_EquipmentId",
                table: "ExerciseChangeEquipment",
                columns: new[] { "ExerciseChangeId", "EquipmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseChangeMuscles_ExerciseChangeId_MuscleGroupId",
                table: "ExerciseChangeMuscles",
                columns: new[] { "ExerciseChangeId", "MuscleGroupId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseChangeMuscles_MuscleGroupId",
                table: "ExerciseChangeMuscles",
                column: "MuscleGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseChanges_CoachId_ExerciseId",
                table: "ExerciseChanges",
                columns: new[] { "CoachId", "ExerciseId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseChanges_ExerciseCategoryId",
                table: "ExerciseChanges",
                column: "ExerciseCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseChanges_ExerciseId",
                table: "ExerciseChanges",
                column: "ExerciseId");

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseChanges_MediaId",
                table: "ExerciseChanges",
                column: "MediaId");

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseChanges_PrimaryMuscleGroupId",
                table: "ExerciseChanges",
                column: "PrimaryMuscleGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_ExerciseChanges_VideoMediaId",
                table: "ExerciseChanges",
                column: "VideoMediaId");

            migrationBuilder.CreateIndex(
                name: "IX_FoodItemChanges_CoachId_FoodItemId",
                table: "FoodItemChanges",
                columns: new[] { "CoachId", "FoodItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FoodItemChanges_FoodCategoryId",
                table: "FoodItemChanges",
                column: "FoodCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_FoodItemChanges_FoodItemId",
                table: "FoodItemChanges",
                column: "FoodItemId");

            migrationBuilder.CreateIndex(
                name: "IX_FoodItemChanges_MediaId",
                table: "FoodItemChanges",
                column: "MediaId");

            migrationBuilder.AddForeignKey(
                name: "FK_FoodUnits_Coaches_CoachId",
                table: "FoodUnits",
                column: "CoachId",
                principalTable: "Coaches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_FoodUnits_FoodUnits_ReplacesUnitId",
                table: "FoodUnits",
                column: "ReplacesUnitId",
                principalTable: "FoodUnits",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FoodUnits_Coaches_CoachId",
                table: "FoodUnits");

            migrationBuilder.DropForeignKey(
                name: "FK_FoodUnits_FoodUnits_ReplacesUnitId",
                table: "FoodUnits");

            migrationBuilder.DropTable(
                name: "ExerciseChangeEquipment");

            migrationBuilder.DropTable(
                name: "ExerciseChangeMuscles");

            migrationBuilder.DropTable(
                name: "FoodItemChanges");

            migrationBuilder.DropTable(
                name: "ExerciseChanges");

            migrationBuilder.DropIndex(
                name: "IX_FoodUnits_CoachId_ReplacesUnitId",
                table: "FoodUnits");

            migrationBuilder.DropIndex(
                name: "IX_FoodUnits_ReplacesUnitId",
                table: "FoodUnits");

            migrationBuilder.DropColumn(
                name: "CoachId",
                table: "FoodUnits");

            migrationBuilder.DropColumn(
                name: "ReplacesUnitId",
                table: "FoodUnits");
        }
    }
}
