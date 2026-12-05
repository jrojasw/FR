import "server-only";
import { prisma } from "@/lib/prisma";
import type { ReportStatus, Empresa } from "@/generated/prisma/enums";

export type RegistryFilters = {
  year?: number;
  month?: number;
  status?: ReportStatus;
  empresa?: Empresa;
};

export async function fetchRegistryReports(filters: RegistryFilters) {
  const where: Record<string, unknown> = { status: { not: "DRAFT" } };

  if (filters.status) {
    where.status = filters.status;
  }

  if (filters.empresa) {
    where.empresa = filters.empresa;
  }

  if (filters.year && filters.month) {
    where.fecha = {
      gte: new Date(Date.UTC(filters.year, filters.month - 1, 1)),
      lt: new Date(Date.UTC(filters.year, filters.month, 1)),
    };
  } else if (filters.year) {
    where.fecha = {
      gte: new Date(Date.UTC(filters.year, 0, 1)),
      lt: new Date(Date.UTC(filters.year + 1, 0, 1)),
    };
  }

  return prisma.expenseReport.findMany({
    where,
    include: {
      user: { select: { name: true, email: true } },
      items: true,
      attachments: true,
    },
    orderBy: { fecha: "desc" },
  });
}

export type RegistryReport = Awaited<ReturnType<typeof fetchRegistryReports>>[number];

export function groupByDate(reports: RegistryReport[]) {
  const groups = new Map<string, Map<string, Map<string, RegistryReport[]>>>();

  for (const report of reports) {
    const y = String(report.fecha.getUTCFullYear());
    const m = String(report.fecha.getUTCMonth() + 1).padStart(2, "0");
    const d = String(report.fecha.getUTCDate()).padStart(2, "0");

    if (!groups.has(y)) groups.set(y, new Map());
    const yearMap = groups.get(y)!;
    if (!yearMap.has(m)) yearMap.set(m, new Map());
    const monthMap = yearMap.get(m)!;
    if (!monthMap.has(d)) monthMap.set(d, []);
    monthMap.get(d)!.push(report);
  }

  return groups;
}

export type RegistrySortField = "fecha" | "correlativo" | "usuario" | "totalRendido" | "estado" | "empresa";
export type RegistrySortDirection = "asc" | "desc";

const ESTADO_ORDER: Record<string, number> = { SUBMITTED: 0, APPROVED: 1, REJECTED: 2, PAID: 3 };

function compareReports(a: RegistryReport, b: RegistryReport, field: RegistrySortField): number {
  switch (field) {
    case "correlativo":
      return a.correlativo - b.correlativo;
    case "usuario":
      return (a.user.name ?? a.user.email).localeCompare(b.user.name ?? b.user.email);
    case "totalRendido":
      return Number(a.totalRendido.toString()) - Number(b.totalRendido.toString());
    case "estado":
      return (ESTADO_ORDER[a.status] ?? 99) - (ESTADO_ORDER[b.status] ?? 99);
    case "empresa":
      return (a.empresa ?? "").localeCompare(b.empresa ?? "");
    case "fecha":
    default:
      return a.fecha.getTime() - b.fecha.getTime();
  }
}

// Orden pedido por quien mira el Registro (ej. de mayor a menor monto). No
// se aplica antes de agrupar por Año/Mes/Día: eso mezclaría el orden de los
// propios grupos. Se usa solo para ordenar las filas DENTRO de cada día.
export function sortReports(
  reports: RegistryReport[],
  field: RegistrySortField = "fecha",
  direction: RegistrySortDirection = "desc"
): RegistryReport[] {
  const sorted = [...reports].sort((a, b) => compareReports(a, b, field));
  return direction === "desc" ? sorted.reverse() : sorted;
}

export async function listReportYears(): Promise<number[]> {
  const reports = await prisma.expenseReport.findMany({
    where: { status: { not: "DRAFT" } },
    select: { fecha: true },
  });
  const years = new Set(reports.map((r) => r.fecha.getUTCFullYear()));
  return Array.from(years).sort((a, b) => b - a);
}
