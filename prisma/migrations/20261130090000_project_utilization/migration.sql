-- AlterTable
ALTER TABLE "Member" ADD COLUMN     "company" TEXT NOT NULL DEFAULT '',
ADD COLUMN     "employeeCode" TEXT NOT NULL DEFAULT '',
ADD COLUMN     "hiringDate" DATE,
ADD COLUMN     "team" TEXT NOT NULL DEFAULT '';

-- CreateTable
CREATE TABLE "Product" (
    "id" TEXT NOT NULL,
    "name" TEXT NOT NULL,
    "sortOrder" INTEGER NOT NULL DEFAULT 0,
    "active" BOOLEAN NOT NULL DEFAULT true,
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "updatedAt" TIMESTAMP(3) NOT NULL,

    CONSTRAINT "Product_pkey" PRIMARY KEY ("id")
);

-- CreateTable
CREATE TABLE "UtilizationEntry" (
    "id" TEXT NOT NULL,
    "memberId" TEXT NOT NULL,
    "date" DATE NOT NULL,
    "productId" TEXT,
    "kind" TEXT NOT NULL,
    "savedById" TEXT,
    "savedAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "UtilizationEntry_pkey" PRIMARY KEY ("id")
);

-- CreateIndex
CREATE UNIQUE INDEX "Product_name_key" ON "Product"("name");

-- CreateIndex
CREATE INDEX "UtilizationEntry_date_memberId_idx" ON "UtilizationEntry"("date", "memberId");

-- CreateIndex
CREATE INDEX "UtilizationEntry_memberId_date_idx" ON "UtilizationEntry"("memberId", "date");

-- CreateIndex
CREATE INDEX "UtilizationEntry_productId_idx" ON "UtilizationEntry"("productId");

-- AddForeignKey
ALTER TABLE "UtilizationEntry" ADD CONSTRAINT "UtilizationEntry_memberId_fkey" FOREIGN KEY ("memberId") REFERENCES "Member"("id") ON DELETE CASCADE ON UPDATE CASCADE;

-- AddForeignKey
ALTER TABLE "UtilizationEntry" ADD CONSTRAINT "UtilizationEntry_productId_fkey" FOREIGN KEY ("productId") REFERENCES "Product"("id") ON DELETE RESTRICT ON UPDATE CASCADE;


-- Starting product list (from ACT's Utilization Report workbook). Products are edited on the Settings page.
INSERT INTO "Product" ("id", "name", "sortOrder", "active", "updatedAt") VALUES
  ('product-01', 'MAESTRO', 1, true, CURRENT_TIMESTAMP),
  ('product-02', 'SONATA', 2, true, CURRENT_TIMESTAMP),
  ('product-03', 'FATORTY EGYPT', 3, true, CURRENT_TIMESTAMP),
  ('product-04', 'FATORTY KSA', 4, true, CURRENT_TIMESTAMP),
  ('product-05', 'FATORTY UAE', 5, true, CURRENT_TIMESTAMP),
  ('product-06', 'FISCAL - CAPO VERDE', 6, true, CURRENT_TIMESTAMP),
  ('product-07', 'FISCAL - CONGO DRC', 7, true, CURRENT_TIMESTAMP),
  ('product-08', 'FISCAL - IVORY COAST', 8, true, CURRENT_TIMESTAMP),
  ('product-09', 'FISCAL - RWANDA', 9, true, CURRENT_TIMESTAMP),
  ('product-10', 'FISCAL - TUNISIA', 10, true, CURRENT_TIMESTAMP),
  ('product-11', 'ACT PRO', 11, true, CURRENT_TIMESTAMP),
  ('product-12', 'Tia Xanadu', 12, true, CURRENT_TIMESTAMP),
  ('product-13', 'INTEGRATION TOOLS', 13, true, CURRENT_TIMESTAMP),
  ('product-14', 'ACT Business Plan', 14, true, CURRENT_TIMESTAMP);
