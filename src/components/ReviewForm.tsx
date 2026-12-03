"use client";

import { useActionState } from "react";
import { reviewReportAction, type ReviewState } from "@/app/aprobaciones/actions";
import { empresaLabels } from "@/lib/format";

const initialState: ReviewState = {};

export function ReviewForm({
  reportId,
  esReembolsoEntreEmpresas = false,
  empresaBeneficiaria = null,
}: {
  reportId: string;
  esReembolsoEntreEmpresas?: boolean;
  empresaBeneficiaria?: string | null;
}) {
  const boundAction = reviewReportAction.bind(null, reportId);
  const [state, formAction, pending] = useActionState(boundAction, initialState);

  return (
    <form action={formAction} className="space-y-4 rounded-lg border border-slate-200 bg-white p-5 shadow-sm">
      <h2 className="text-lg font-semibold text-slate-900">Decisión</h2>
      {esReembolsoEntreEmpresas && (
        <p className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-800">
          Esta rendición es un <strong>reembolso ENTRE EMPRESAS</strong>.{" "}
          {empresaBeneficiaria ? empresaLabels[empresaBeneficiaria] ?? empresaBeneficiaria : "La otra empresa"} debe
          recibir el reembolso, así que la empresa que paga debe ser la otra.
        </p>
      )}
      <div>
        <label htmlFor="empresa" className="block text-sm font-medium text-slate-700">
          Empresa que paga
        </label>
        <p className="mt-1 text-xs text-slate-500">
          Solo se necesita para aprobar: define con qué cuenta sale el pago.
        </p>
        <select
          id="empresa"
          name="empresa"
          required
          defaultValue=""
          className="mt-1 w-full max-w-xs rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
        >
          <option value="" disabled>
            Selecciona una empresa
          </option>
          {(["CPY_NOS", "COPAYAPU_NOS"] as const)
            .filter((empresa) => !esReembolsoEntreEmpresas || empresa !== empresaBeneficiaria)
            .map((empresa) => (
              <option key={empresa} value={empresa}>
                {empresaLabels[empresa]}
              </option>
            ))}
        </select>
      </div>
      <div>
        <label htmlFor="reviewComment" className="block text-sm font-medium text-slate-700">
          Comentario (opcional)
        </label>
        <textarea
          id="reviewComment"
          name="reviewComment"
          rows={3}
          className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
        />
      </div>
      {state?.error ? (
        <p role="alert" className="text-sm text-red-600">
          {state.error}
        </p>
      ) : null}
      <div className="flex gap-3">
        <button
          type="submit"
          name="decision"
          value="APPROVED"
          disabled={pending}
          className="rounded-md bg-emerald-600 px-4 py-2 text-sm font-semibold text-white hover:bg-emerald-700 disabled:opacity-60"
        >
          Aprobar
        </button>
        <button
          type="submit"
          name="decision"
          value="REJECTED"
          formNoValidate
          disabled={pending}
          className="rounded-md bg-red-600 px-4 py-2 text-sm font-semibold text-white hover:bg-red-700 disabled:opacity-60"
        >
          Rechazar
        </button>
      </div>
    </form>
  );
}
