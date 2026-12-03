-- AlterTable
ALTER TABLE "ExpenseReport" ADD COLUMN     "empresaBeneficiaria" "Empresa",
ADD COLUMN     "esReembolsoEntreEmpresas" BOOLEAN NOT NULL DEFAULT false;
