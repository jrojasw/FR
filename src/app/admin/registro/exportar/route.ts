import { NextResponse } from "next/server";
import type { NextRequest } from "next/server";
import { getSession } from "@/lib/auth";
import { canViewRegistry } from "@/lib/roles";
import { fetchRegistryReports, sortReports, type RegistrySortField, type RegistrySortDirection } from "@/lib/registry";
import { buildExportRows, buildXlsxBuffer, buildCsv } from "@/lib/export";
import type { ReportStatus, Empresa } from "@/generated/prisma/enums";

export async function GET(request: NextRequest) {
  const session = await getSession();
  if (!session || (session.role !== "ADMIN" && !canViewRegistry(session))) {
    return NextResponse.json({ error: "No autorizado" }, { status: 401 });
  }

  const { searchParams } = new URL(request.url);
  const formato = searchParams.get("formato") === "csv" ? "csv" : "xlsx";
  const year = searchParams.get("year") ? Number(searchParams.get("year")) : undefined;
  const month = searchParams.get("month") ? Number(searchParams.get("month")) : undefined;
  const statusParam = searchParams.get("status");
  const status = statusParam && statusParam !== "ALL" ? (statusParam as ReportStatus) : undefined;
  const empresaParam = searchParams.get("empresa");
  const empresa = empresaParam && empresaParam !== "ALL" ? (empresaParam as Empresa) : undefined;
  const sortField = (searchParams.get("sort") as RegistrySortField) || "fecha";
  const sortDirection: RegistrySortDirection = searchParams.get("dir") === "asc" ? "asc" : "desc";

  const reports = await fetchRegistryReports({ year, month, status, empresa });
  const rows = buildExportRows(sortReports(reports, sortField, sortDirection));

  if (formato === "csv") {
    const csv = buildCsv(rows);
    return new NextResponse(csv, {
      headers: {
        "Content-Type": "text/csv; charset=utf-8",
        "Content-Disposition": 'attachment; filename="rendiciones.csv"',
      },
    });
  }

  const buffer = await buildXlsxBuffer(rows);
  return new NextResponse(new Uint8Array(buffer), {
    headers: {
      "Content-Type": "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
      "Content-Disposition": 'attachment; filename="rendiciones.xlsx"',
    },
  });
}
