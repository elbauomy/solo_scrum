BEGIN TRY

BEGIN TRAN;

-- AlterTable
ALTER TABLE [dbo].[Member] ADD [company] NVARCHAR(100) NOT NULL CONSTRAINT [Member_company_df] DEFAULT '',
[employeeCode] NVARCHAR(30) NOT NULL CONSTRAINT [Member_employeeCode_df] DEFAULT '',
[hiringDate] DATE,
[team] NVARCHAR(100) NOT NULL CONSTRAINT [Member_team_df] DEFAULT '';

-- CreateTable
CREATE TABLE [dbo].[Product] (
    [id] NVARCHAR(36) NOT NULL,
    [name] NVARCHAR(100) NOT NULL,
    [sortOrder] INT NOT NULL CONSTRAINT [Product_sortOrder_df] DEFAULT 0,
    [active] BIT NOT NULL CONSTRAINT [Product_active_df] DEFAULT 1,
    [createdAt] DATETIME2 NOT NULL CONSTRAINT [Product_createdAt_df] DEFAULT CURRENT_TIMESTAMP,
    [updatedAt] DATETIME2 NOT NULL,
    CONSTRAINT [Product_pkey] PRIMARY KEY CLUSTERED ([id]),
    CONSTRAINT [Product_name_key] UNIQUE NONCLUSTERED ([name])
);

-- CreateTable
CREATE TABLE [dbo].[UtilizationEntry] (
    [id] NVARCHAR(36) NOT NULL,
    [memberId] NVARCHAR(36) NOT NULL,
    [date] DATE NOT NULL,
    [productId] NVARCHAR(36),
    [kind] NVARCHAR(20) NOT NULL,
    [savedById] NVARCHAR(36),
    [savedAt] DATETIME2 NOT NULL CONSTRAINT [UtilizationEntry_savedAt_df] DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT [UtilizationEntry_pkey] PRIMARY KEY CLUSTERED ([id])
);

-- CreateIndex
CREATE NONCLUSTERED INDEX [UtilizationEntry_date_memberId_idx] ON [dbo].[UtilizationEntry]([date], [memberId]);

-- CreateIndex
CREATE NONCLUSTERED INDEX [UtilizationEntry_memberId_date_idx] ON [dbo].[UtilizationEntry]([memberId], [date]);

-- CreateIndex
CREATE NONCLUSTERED INDEX [UtilizationEntry_productId_idx] ON [dbo].[UtilizationEntry]([productId]);

-- AddForeignKey
ALTER TABLE [dbo].[UtilizationEntry] ADD CONSTRAINT [UtilizationEntry_memberId_fkey] FOREIGN KEY ([memberId]) REFERENCES [dbo].[Member]([id]) ON DELETE CASCADE ON UPDATE NO ACTION;

-- AddForeignKey
ALTER TABLE [dbo].[UtilizationEntry] ADD CONSTRAINT [UtilizationEntry_productId_fkey] FOREIGN KEY ([productId]) REFERENCES [dbo].[Product]([id]) ON DELETE NO ACTION ON UPDATE NO ACTION;

-- Starting product list (from ACT's Utilization Report workbook). Products are edited on the Settings page.
INSERT INTO [dbo].[Product] ([id], [name], [sortOrder], [active], [updatedAt]) VALUES
  (N'product-01', N'MAESTRO', 1, 1, CURRENT_TIMESTAMP),
  (N'product-02', N'SONATA', 2, 1, CURRENT_TIMESTAMP),
  (N'product-03', N'FATORTY EGYPT', 3, 1, CURRENT_TIMESTAMP),
  (N'product-04', N'FATORTY KSA', 4, 1, CURRENT_TIMESTAMP),
  (N'product-05', N'FATORTY UAE', 5, 1, CURRENT_TIMESTAMP),
  (N'product-06', N'FISCAL - CAPO VERDE', 6, 1, CURRENT_TIMESTAMP),
  (N'product-07', N'FISCAL - CONGO DRC', 7, 1, CURRENT_TIMESTAMP),
  (N'product-08', N'FISCAL - IVORY COAST', 8, 1, CURRENT_TIMESTAMP),
  (N'product-09', N'FISCAL - RWANDA', 9, 1, CURRENT_TIMESTAMP),
  (N'product-10', N'FISCAL - TUNISIA', 10, 1, CURRENT_TIMESTAMP),
  (N'product-11', N'ACT PRO', 11, 1, CURRENT_TIMESTAMP),
  (N'product-12', N'Tia Xanadu', 12, 1, CURRENT_TIMESTAMP),
  (N'product-13', N'INTEGRATION TOOLS', 13, 1, CURRENT_TIMESTAMP),
  (N'product-14', N'ACT Business Plan', 14, 1, CURRENT_TIMESTAMP);

COMMIT TRAN;

END TRY
BEGIN CATCH

IF @@TRANCOUNT > 0
BEGIN
    ROLLBACK TRAN;
END;
THROW

END CATCH

