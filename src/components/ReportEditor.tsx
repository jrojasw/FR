"use client";

import { useMemo, useRef, useState, useTransition } from "react";
import { useRouter } from "next/navigation";
import {
  finalizeReportAction,
  checkDuplicateDocumentAction,
  acknowledgeDuplicateDocumentAction,
  lookupPersonByRutAction,
} from "@/app/rendiciones/actions";
import { AttachmentUploader, type DocumentSuggestion } from "@/components/AttachmentUploader";
import { SignaturePad } from "@/components/SignaturePad";
import { DuplicateDocumentModal } from "@/components/DuplicateDocumentModal";
import { computeTotals } from "@/lib/reports";
import { formatCurrency, documentTypeLabels } from "@/lib/format";
import { formatRut } from "@/lib/rut";
import type { DuplicateDocumentMatch } from "@/lib/duplicate-documents";

type ItemRow = {
  glosa: string;
  proveedor: string;
  tipoDocumento: "BOLETA" | "FACTURA" | "RECIBO" | "RETIRO";
  numeroDocumento: string;
  montoTotal: string;
};

type Attachment = { id: string; fileName: string; mimeType: string; kind: "PHOTO" | "DOCUMENT" };

type SubmitAction = (reportId: string, formData: FormData) => Promise<{ error?: string } | undefined>;

function emptyRow(): ItemRow {
  return { glosa: "", proveedor: "", tipoDocumento: "BOLETA", numeroDocumento: "", montoTotal: "" };
}

// Nombre/apellido van en campos separados y no aceptan espacios, para que
// nadie escriba el nombre completo en un solo campo.
function stripSpaces(value: string) {
  return value.replace(/\s/g, "");
}

export function ReportEditor({
  reportId,
  correlativo,
  initial,
  initialAttachments,
  submitAction = finalizeReportAction,
  submitLabel = "Enviar rendición",
  submittingLabel = "Enviando…",
  isAdmin = false,
}: {
  reportId: string;
  correlativo: number;
  initial: {
    nombre: string;
    apellido: string;
    segundoApellido: string;
    cargo: string;
    fecha: string;
    rut?: string;
    esParaOtraPersona?: boolean;
    beneficiarioNombre?: string;
    beneficiarioApellido?: string;
    beneficiarioSegundoApellido?: string;
    beneficiarioEmail?: string;
    beneficiarioRut?: string;
    esReembolsoEntreEmpresas?: boolean;
    empresaBeneficiaria?: string;
    signatureData?: string;
    items?: { glosa: string; proveedor: string; tipoDocumento: ItemRow["tipoDocumento"]; numeroDocumento: string; montoTotal: string }[];
  };
  initialAttachments: Attachment[];
  submitAction?: SubmitAction;
  submitLabel?: string;
  submittingLabel?: string;
  // Solo el administrador puede marcar una rendición como reembolso ENTRE
  // EMPRESAS (Copayapu Nos <-> Cpy Nos) en vez de a nombre de una persona.
  isAdmin?: boolean;
}) {
  const router = useRouter();
  const [nombre, setNombre] = useState(initial.nombre);
  const [apellido, setApellido] = useState(initial.apellido);
  const [segundoApellido, setSegundoApellido] = useState(initial.segundoApellido);
  const [cargo, setCargo] = useState(initial.cargo);
  const [fecha, setFecha] = useState(initial.fecha);
  const [esParaOtraPersona, setEsParaOtraPersona] = useState(initial.esParaOtraPersona ?? false);
  const [beneficiarioNombre, setBeneficiarioNombre] = useState(initial.beneficiarioNombre ?? "");
  const [beneficiarioApellido, setBeneficiarioApellido] = useState(initial.beneficiarioApellido ?? "");
  const [beneficiarioSegundoApellido, setBeneficiarioSegundoApellido] = useState(
    initial.beneficiarioSegundoApellido ?? ""
  );
  const [beneficiarioEmailUsuario, setBeneficiarioEmailUsuario] = useState(
    initial.beneficiarioEmail?.split("@")[0] ?? ""
  );
  const [beneficiarioEmailProveedor, setBeneficiarioEmailProveedor] = useState(
    initial.beneficiarioEmail?.split("@")[1] ?? ""
  );
  const [beneficiarioRut, setBeneficiarioRut] = useState(initial.beneficiarioRut ?? "");
  const [esReembolsoEntreEmpresas, setEsReembolsoEntreEmpresas] = useState(
    initial.esReembolsoEntreEmpresas ?? false
  );
  const [empresaBeneficiaria, setEmpresaBeneficiaria] = useState(initial.empresaBeneficiaria ?? "");
  const [items, setItems] = useState<ItemRow[]>(initial.items?.length ? initial.items : [emptyRow()]);
  const [rut, setRut] = useState(initial.rut ?? "");
  const [signatureData, setSignatureData] = useState(initial.signatureData ?? "");
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();

  // Aviso de "N° de documento repetido": se consulta al salir del campo, y
  // si ya se aceptó una vez para el mismo valor no se vuelve a molestar.
  const [duplicateCheck, setDuplicateCheck] = useState<{
    index: number;
    match: Extract<DuplicateDocumentMatch, { kind: "exact" | "number" }>;
  } | null>(null);
  const [acknowledgingDuplicate, setAcknowledgingDuplicate] = useState(false);
  const acknowledgedDuplicates = useRef<Set<string>>(new Set());

  // Aviso de "se completó solo" tras leer una boleta/factura subida.
  const [ocrNotice, setOcrNotice] = useState<string | null>(null);
  const [rutLookupNotice, setRutLookupNotice] = useState<string | null>(null);
  const [ownRutLookupNotice, setOwnRutLookupNotice] = useState<string | null>(null);

  const encabezadoRef = useRef<HTMLDivElement>(null);
  const detalleRef = useRef<HTMLDivElement>(null);
  const adjuntosRef = useRef<HTMLDivElement>(null);
  const firmaRef = useRef<HTMLDivElement>(null);

  function failWith(message: string, ref?: React.RefObject<HTMLDivElement | null>) {
    setError(message);
    ref?.current?.scrollIntoView({ behavior: "smooth", block: "start" });
  }

  const totals = useMemo(
    () => computeTotals(items.map((i) => ({ montoTotal: Number(i.montoTotal) || 0 }))),
    [items]
  );

  function updateItem(index: number, patch: Partial<ItemRow>) {
    setItems((prev) => prev.map((row, i) => (i === index ? { ...row, ...patch } : row)));
  }

  function addItem() {
    setItems((prev) => [...prev, emptyRow()]);
  }

  function removeItem(index: number) {
    setItems((prev) => prev.filter((_, i) => i !== index));
  }

  function isRowEmpty(row: ItemRow) {
    return !row.glosa.trim() && !row.proveedor.trim() && !row.numeroDocumento.trim() && !row.montoTotal.trim();
  }

  const KNOWN_TIPOS = new Set(["BOLETA", "FACTURA", "RECIBO", "RETIRO"]);

  // Al subir una foto o PDF de una boleta/factura, se lee sola y se llena
  // una línea del detalle con lo que se pudo reconocer (queda editable por
  // si la lectura se equivocó en algo).
  function handleDocumentSuggestion(suggestion: DocumentSuggestion) {
    const patch: Partial<ItemRow> = {};
    if (suggestion.tipoDocumento && KNOWN_TIPOS.has(suggestion.tipoDocumento)) {
      patch.tipoDocumento = suggestion.tipoDocumento as ItemRow["tipoDocumento"];
    }
    if (suggestion.numeroDocumento) patch.numeroDocumento = suggestion.numeroDocumento;
    if (suggestion.proveedor) patch.proveedor = suggestion.proveedor;
    if (suggestion.montoTotal) patch.montoTotal = suggestion.montoTotal;
    if (suggestion.glosa) patch.glosa = suggestion.glosa;
    if (Object.keys(patch).length === 0) return;

    setItems((prev) => {
      if (prev.length === 1 && isRowEmpty(prev[0])) {
        return [{ ...prev[0], ...patch }];
      }
      return [...prev, { ...emptyRow(), ...patch }];
    });
    setOcrNotice(
      `Se completó una línea del detalle leyendo ${suggestion.proveedor ?? "el documento"} automáticamente. Revísala antes de enviar.`
    );
  }

  // Al salir de tu propio RUT, si ya apareció antes en el sistema se
  // sugiere tu nombre y apellidos (solo rellena lo que esté vacío).
  async function handleRutBlur() {
    const value = rut.trim();
    if (!value) return;
    const person = await lookupPersonByRutAction(value);
    if (!person) return;

    // Se usa la forma funcional de los setState (no el valor ya leído más
    // arriba) porque esta respuesta llega después de una espera de red: si
    // para entonces ya se escribió el campo a mano, lo que importa es el
    // valor MÁS RECIENTE, no el que había al salir del RUT. De lo contrario
    // se puede pisar o mezclar lo recién escrito con lo autocompletado.
    const hadSomethingToFill =
      (Boolean(person.nombre) && !nombre.trim()) ||
      (Boolean(person.apellido) && !apellido.trim()) ||
      (Boolean(person.segundoApellido) && !segundoApellido.trim());

    if (person.nombre) {
      const nombreSugerido = person.nombre;
      setNombre((current) => (current.trim() ? current : nombreSugerido));
    }
    if (person.apellido) {
      const apellidoSugerido = person.apellido;
      setApellido((current) => (current.trim() ? current : apellidoSugerido));
    }
    if (person.segundoApellido) {
      const segundoApellidoSugerido = person.segundoApellido;
      setSegundoApellido((current) => (current.trim() ? current : segundoApellidoSugerido));
    }
    if (hadSomethingToFill) {
      setOwnRutLookupNotice("Se completaron nombre y apellidos de una rendición anterior con este mismo RUT.");
    }
  }

  // Al salir del RUT del beneficiario, si ya apareció antes en el sistema
  // se sugiere su nombre y correo (solo rellena lo que esté vacío, nunca
  // pisa lo que ya se haya escrito a mano).
  async function handleBeneficiarioRutBlur() {
    const value = beneficiarioRut.trim();
    if (!value) return;
    const person = await lookupPersonByRutAction(value);
    if (!person) return;

    // Misma razón que en handleRutBlur: se usa la forma funcional de los
    // setState para no pisar ni mezclar lo escrito a mano mientras se
    // esperaba la respuesta del servidor.
    const hadSomethingToFill =
      (Boolean(person.nombre) && !beneficiarioNombre.trim()) ||
      (Boolean(person.apellido) && !beneficiarioApellido.trim()) ||
      (Boolean(person.segundoApellido) && !beneficiarioSegundoApellido.trim()) ||
      (Boolean(person.email) && !beneficiarioEmailUsuario.trim() && !beneficiarioEmailProveedor.trim());

    if (person.nombre) {
      const nombreSugerido = person.nombre;
      setBeneficiarioNombre((current) => (current.trim() ? current : nombreSugerido));
    }
    if (person.apellido) {
      const apellidoSugerido = person.apellido;
      setBeneficiarioApellido((current) => (current.trim() ? current : apellidoSugerido));
    }
    if (person.segundoApellido) {
      const segundoApellidoSugerido = person.segundoApellido;
      setBeneficiarioSegundoApellido((current) => (current.trim() ? current : segundoApellidoSugerido));
    }
    if (person.email) {
      const [usuarioSugerido, proveedorSugerido] = person.email.split("@");
      if (usuarioSugerido) {
        setBeneficiarioEmailUsuario((current) => (current.trim() ? current : usuarioSugerido));
      }
      if (proveedorSugerido) {
        setBeneficiarioEmailProveedor((current) => (current.trim() ? current : proveedorSugerido));
      }
    }
    if (hadSomethingToFill) {
      setRutLookupNotice("Se completaron nombre y correo de una rendición anterior con este mismo RUT.");
    }
  }

  async function checkDuplicateForRow(index: number) {
    const row = items[index];
    const numero = row.numeroDocumento.trim();
    if (!numero) return;

    const key = `${index}:${row.tipoDocumento}:${numero}`;
    if (acknowledgedDuplicates.current.has(key)) return;

    const match = await checkDuplicateDocumentAction(row.tipoDocumento, numero, reportId);
    if (match.kind !== "none") {
      setDuplicateCheck({ index, match });
    }
  }

  async function acceptDuplicateAndContinue() {
    if (!duplicateCheck || duplicateCheck.match.kind !== "number") return;
    const row = items[duplicateCheck.index];
    const numero = row.numeroDocumento.trim();

    setAcknowledgingDuplicate(true);
    try {
      await acknowledgeDuplicateDocumentAction(reportId, row.tipoDocumento, numero, duplicateCheck.match.matchedReportId);
      acknowledgedDuplicates.current.add(`${duplicateCheck.index}:${row.tipoDocumento}:${numero}`);
      setDuplicateCheck(null);
    } finally {
      setAcknowledgingDuplicate(false);
    }
  }

  function handleSubmit() {
    setError(null);

    if (!rut.trim()) {
      failWith("Ingresa el RUT.", encabezadoRef);
      return;
    }
    if (!nombre.trim() || !apellido.trim() || !segundoApellido.trim() || !cargo.trim() || !fecha) {
      failWith(
        "Completa todos los datos del encabezado (nombre, apellido y segundo apellido son obligatorios).",
        encabezadoRef
      );
      return;
    }
    if (esParaOtraPersona && !beneficiarioRut.trim()) {
      failWith("Ingresa el RUT de la persona a nombre de quien se rinde.", encabezadoRef);
      return;
    }
    if (
      esParaOtraPersona &&
      (!beneficiarioNombre.trim() || !beneficiarioApellido.trim() || !beneficiarioSegundoApellido.trim())
    ) {
      failWith(
        "Ingresa el nombre, apellido y segundo apellido de la persona a nombre de quien se rinde.",
        encabezadoRef
      );
      return;
    }
    if (esReembolsoEntreEmpresas && !empresaBeneficiaria) {
      failWith("Selecciona qué empresa debe recibir el reembolso.", encabezadoRef);
      return;
    }
    const validItems = items.filter(
      (i) => i.glosa.trim() && i.proveedor.trim() && i.numeroDocumento.trim() && i.montoTotal
    );
    if (validItems.length === 0) {
      failWith("Agrega al menos un documento en el detalle (glosa, proveedor, N° documento y monto).", detalleRef);
      return;
    }
    if (!signatureData) {
      failWith("Falta la firma.", firmaRef);
      return;
    }

    const beneficiarioEmail =
      beneficiarioEmailUsuario.trim() && beneficiarioEmailProveedor.trim()
        ? `${beneficiarioEmailUsuario.trim()}@${beneficiarioEmailProveedor.trim()}`
        : "";

    const formData = new FormData();
    formData.set("nombre", nombre.trim());
    formData.set("apellido", apellido.trim());
    formData.set("segundoApellido", segundoApellido.trim());
    formData.set("cargo", cargo.trim());
    formData.set("fecha", fecha);
    formData.set("esParaOtraPersona", esParaOtraPersona ? "true" : "false");
    formData.set("beneficiarioNombre", beneficiarioNombre.trim());
    formData.set("beneficiarioApellido", beneficiarioApellido.trim());
    formData.set("beneficiarioSegundoApellido", beneficiarioSegundoApellido.trim());
    formData.set("beneficiarioEmail", beneficiarioEmail);
    formData.set("esReembolsoEntreEmpresas", esReembolsoEntreEmpresas ? "true" : "false");
    formData.set("empresaBeneficiaria", empresaBeneficiaria);
    formData.set("items", JSON.stringify(validItems.map((i) => ({ ...i, montoTotal: Number(i.montoTotal) }))));
    formData.set("rut", rut.trim());
    formData.set("beneficiarioRut", beneficiarioRut.trim());
    formData.set("signatureData", signatureData);

    startTransition(async () => {
      const result = await submitAction(reportId, formData);
      if (result?.error) {
        const ref = /adjunt|comprobante/i.test(result.error)
          ? adjuntosRef
          : /rendido en la Rendición/i.test(result.error)
            ? detalleRef
            : undefined;
        failWith(result.error, ref);
      } else {
        router.refresh();
      }
    });
  }

  return (
    <div className="space-y-8">
      {duplicateCheck ? (
        <DuplicateDocumentModal
          match={duplicateCheck.match}
          numeroDocumento={items[duplicateCheck.index]?.numeroDocumento.trim() ?? ""}
          acknowledging={acknowledgingDuplicate}
          onCorrect={() => setDuplicateCheck(null)}
          onAcceptAndContinue={acceptDuplicateAndContinue}
        />
      ) : null}

      {error ? (
        <div
          role="alert"
          className="sticky top-2 z-10 rounded-md border border-red-300 bg-red-50 px-4 py-3 text-sm font-medium text-red-800 shadow-md"
        >
          {error}
        </div>
      ) : null}

      <section ref={encabezadoRef} className="scroll-mt-4 rounded-lg border border-slate-200 bg-white p-5 shadow-sm">
        <div className="flex items-center justify-between">
          <h2 className="text-lg font-semibold text-slate-900">Encabezado</h2>
          <span className="rounded-full bg-slate-100 px-3 py-1 text-sm font-medium text-slate-700">
            N° {correlativo}
          </span>
        </div>
        <div className="mt-4 rounded-md border border-slate-200 bg-slate-50 p-4">
          <p className="text-sm font-medium text-slate-700">
            ¿Esta rendición es a nombre de otra persona?
          </p>
          <div className="mt-2 flex gap-2">
            <button
              type="button"
              onClick={() => {
                setEsParaOtraPersona(false);
                setEsReembolsoEntreEmpresas(false);
              }}
              className={`rounded-md border px-4 py-1.5 text-sm font-medium ${
                !esParaOtraPersona && !esReembolsoEntreEmpresas
                  ? "border-slate-900 bg-slate-900 text-white"
                  : "border-slate-300 bg-white text-slate-700 hover:bg-slate-100"
              }`}
            >
              No
            </button>
            <button
              type="button"
              onClick={() => {
                setEsParaOtraPersona(true);
                setEsReembolsoEntreEmpresas(false);
              }}
              className={`rounded-md border px-4 py-1.5 text-sm font-medium ${
                esParaOtraPersona
                  ? "border-slate-900 bg-slate-900 text-white"
                  : "border-slate-300 bg-white text-slate-700 hover:bg-slate-100"
              }`}
            >
              Sí
            </button>
            {isAdmin && (
              <button
                type="button"
                onClick={() => {
                  setEsParaOtraPersona(false);
                  setEsReembolsoEntreEmpresas(true);
                }}
                className={`rounded-md border px-4 py-1.5 text-sm font-medium ${
                  esReembolsoEntreEmpresas
                    ? "border-slate-900 bg-slate-900 text-white"
                    : "border-slate-300 bg-white text-slate-700 hover:bg-slate-100"
                }`}
              >
                Entre empresas
              </button>
            )}
          </div>
        </div>

        <p className="mt-4 text-xs font-medium uppercase tracking-wide text-slate-500">
          {esParaOtraPersona ? "Datos de quien ingresa la rendición" : "Tus datos"}
        </p>
        <div className="mt-2 grid grid-cols-1 gap-4 sm:grid-cols-2">
          <div>
            <label htmlFor="rut" className="block text-sm font-medium text-slate-700">RUT</label>
            <input
              id="rut"
              value={rut}
              onChange={(e) => setRut(formatRut(e.target.value))}
              onBlur={handleRutBlur}
              placeholder="12.345.678-9"
              className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
            />
            {ownRutLookupNotice ? <p className="mt-1 text-xs text-emerald-700">{ownRutLookupNotice}</p> : null}
          </div>
          <div>
            <label htmlFor="nombre" className="block text-sm font-medium text-slate-700">Nombre</label>
            <input
              id="nombre"
              value={nombre}
              onChange={(e) => setNombre(stripSpaces(e.target.value))}
              placeholder="Sin espacios: solo el nombre"
              className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
            />
          </div>
          <div>
            <label htmlFor="apellido" className="block text-sm font-medium text-slate-700">Apellido</label>
            <input
              id="apellido"
              value={apellido}
              onChange={(e) => setApellido(stripSpaces(e.target.value))}
              placeholder="Sin espacios: solo el apellido paterno"
              className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
            />
          </div>
          <div>
            <label htmlFor="segundoApellido" className="block text-sm font-medium text-slate-700">Segundo apellido</label>
            <input
              id="segundoApellido"
              value={segundoApellido}
              onChange={(e) => setSegundoApellido(stripSpaces(e.target.value))}
              placeholder="Sin espacios: solo el apellido materno"
              className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
            />
          </div>
          <div>
            <label htmlFor="cargo" className="block text-sm font-medium text-slate-700">Cargo</label>
            <input
              id="cargo"
              value={cargo}
              onChange={(e) => setCargo(e.target.value)}
              className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
            />
          </div>
          <div>
            <label htmlFor="fecha" className="block text-sm font-medium text-slate-700">Fecha</label>
            <input
              id="fecha"
              type="date"
              value={fecha}
              onChange={(e) => setFecha(e.target.value)}
              className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
            />
          </div>
        </div>

        {esParaOtraPersona && (
          <>
            <p className="mt-5 text-xs font-medium uppercase tracking-wide text-slate-500">
              Datos de la persona a nombre de quien se rinde
            </p>
            <div className="mt-2 grid grid-cols-1 gap-4 sm:grid-cols-2">
              <div>
                <label htmlFor="beneficiarioRut" className="block text-sm font-medium text-slate-700">RUT</label>
                <input
                  id="beneficiarioRut"
                  value={beneficiarioRut}
                  onChange={(e) => setBeneficiarioRut(formatRut(e.target.value))}
                  onBlur={handleBeneficiarioRutBlur}
                  placeholder="12.345.678-9"
                  className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
                />
                {rutLookupNotice ? <p className="mt-1 text-xs text-emerald-700">{rutLookupNotice}</p> : null}
              </div>
              <div>
                <label htmlFor="beneficiarioNombre" className="block text-sm font-medium text-slate-700">Nombre</label>
                <input
                  id="beneficiarioNombre"
                  value={beneficiarioNombre}
                  onChange={(e) => setBeneficiarioNombre(stripSpaces(e.target.value))}
                  placeholder="Sin espacios: solo el nombre"
                  className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
                />
              </div>
              <div>
                <label htmlFor="beneficiarioApellido" className="block text-sm font-medium text-slate-700">Apellido</label>
                <input
                  id="beneficiarioApellido"
                  value={beneficiarioApellido}
                  onChange={(e) => setBeneficiarioApellido(stripSpaces(e.target.value))}
                  placeholder="Sin espacios: solo el apellido paterno"
                  className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
                />
              </div>
              <div>
                <label htmlFor="beneficiarioSegundoApellido" className="block text-sm font-medium text-slate-700">
                  Segundo apellido
                </label>
                <input
                  id="beneficiarioSegundoApellido"
                  value={beneficiarioSegundoApellido}
                  onChange={(e) => setBeneficiarioSegundoApellido(stripSpaces(e.target.value))}
                  placeholder="Sin espacios: solo el apellido materno"
                  className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
                />
              </div>
              <div className="sm:col-span-2">
                <label htmlFor="beneficiarioEmailUsuario" className="block text-sm font-medium text-slate-700">
                  Correo electrónico <span className="font-normal text-slate-400">(opcional)</span>
                </label>
                <div className="mt-1 flex items-center gap-2">
                  <input
                    id="beneficiarioEmailUsuario"
                    value={beneficiarioEmailUsuario}
                    onChange={(e) => setBeneficiarioEmailUsuario(stripSpaces(e.target.value))}
                    placeholder="nombre.apellido"
                    className="w-full min-w-0 flex-1 rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
                  />
                  <span className="text-sm font-medium text-slate-500">@</span>
                  <input
                    id="beneficiarioEmailProveedor"
                    value={beneficiarioEmailProveedor}
                    onChange={(e) => setBeneficiarioEmailProveedor(stripSpaces(e.target.value))}
                    placeholder="empresa.cl"
                    className="w-full min-w-0 flex-1 rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
                  />
                </div>
              </div>
            </div>
          </>
        )}

        {esReembolsoEntreEmpresas && (
          <>
            <p className="mt-5 text-xs font-medium uppercase tracking-wide text-slate-500">
              Reembolso entre empresas
            </p>
            <div className="mt-2 max-w-xs">
              <label htmlFor="empresaBeneficiaria" className="block text-sm font-medium text-slate-700">
                Empresa que debe recibir el reembolso
              </label>
              <select
                id="empresaBeneficiaria"
                value={empresaBeneficiaria}
                onChange={(e) => setEmpresaBeneficiaria(e.target.value)}
                className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm shadow-sm focus:border-slate-500 focus:outline-none"
              >
                <option value="" disabled>
                  Selecciona una empresa
                </option>
                <option value="CPY_NOS">CPY Nos</option>
                <option value="COPAYAPU_NOS">Copayapu Nos</option>
              </select>
              <p className="mt-1 text-xs text-slate-500">
                La otra empresa es la que pagó y debe devolver la plata; lo confirma el Aprobador al aprobar.
              </p>
            </div>
          </>
        )}
      </section>

      <section ref={adjuntosRef} className="scroll-mt-4 rounded-lg border border-slate-200 bg-white p-5 shadow-sm">
        <h2 className="text-lg font-semibold text-slate-900">Fotos y documentos</h2>
        <p className="mt-1 text-sm text-slate-500">
          Toma fotos de tus boletas/facturas, súbelas desde tu galería, o adjunta un documento digital.
          Se leen solas y completan el detalle de abajo.
        </p>
        <div className="mt-4">
          <AttachmentUploader
            reportId={reportId}
            initialAttachments={initialAttachments}
            allowMobileHandoff={submitAction === finalizeReportAction}
            onSuggestion={handleDocumentSuggestion}
          />
        </div>
        {ocrNotice ? <p className="mt-2 text-sm text-emerald-700">{ocrNotice}</p> : null}
      </section>

      <section ref={detalleRef} className="scroll-mt-4 rounded-lg border border-slate-200 bg-white p-5 shadow-sm">
        <h2 className="text-lg font-semibold text-slate-900">Detalle de documentos</h2>

        {/* Vista móvil: tarjetas con los campos de a dos, sin scroll horizontal */}
        <div className="mt-4 flex flex-col gap-3 sm:hidden">
          {items.map((row, index) => (
            <div key={index} className="rounded-lg border border-slate-200 p-3">
              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label className="mb-1 block text-xs uppercase text-slate-500">Glosa</label>
                  <input
                    value={row.glosa}
                    onChange={(e) => updateItem(index, { glosa: e.target.value })}
                    placeholder="Ej: materiales"
                    className="w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm"
                  />
                </div>
                <div>
                  <label className="mb-1 block text-xs uppercase text-slate-500">Proveedor</label>
                  <input
                    value={row.proveedor}
                    onChange={(e) => updateItem(index, { proveedor: e.target.value })}
                    className="w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm"
                  />
                </div>
                <div>
                  <label className="mb-1 block text-xs uppercase text-slate-500">Tipo documento</label>
                  <select
                    value={row.tipoDocumento}
                    onChange={(e) => updateItem(index, { tipoDocumento: e.target.value as ItemRow["tipoDocumento"] })}
                    className="w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm"
                  >
                    {Object.entries(documentTypeLabels).map(([value, label]) => (
                      <option key={value} value={value}>
                        {label}
                      </option>
                    ))}
                  </select>
                </div>
                <div>
                  <label className="mb-1 block text-xs uppercase text-slate-500">N° documento</label>
                  <input
                    value={row.numeroDocumento}
                    onChange={(e) => updateItem(index, { numeroDocumento: e.target.value })}
                    onBlur={() => checkDuplicateForRow(index)}
                    className="w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm"
                  />
                </div>
                <div>
                  <label className="mb-1 block text-xs uppercase text-slate-500">Monto total</label>
                  <input
                    type="number"
                    min="0"
                    step="1"
                    value={row.montoTotal}
                    onChange={(e) => updateItem(index, { montoTotal: e.target.value })}
                    className="w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm"
                  />
                </div>
                {items.length > 1 && (
                  <div className="flex items-end justify-end">
                    <button
                      type="button"
                      onClick={() => removeItem(index)}
                      className="text-sm text-red-600 hover:text-red-800"
                    >
                      Eliminar
                    </button>
                  </div>
                )}
              </div>
            </div>
          ))}
        </div>

        {/* Vista escritorio/tablet: tabla */}
        <div className="mt-4 hidden overflow-x-auto sm:block">
          <table className="w-full min-w-[760px] text-left text-sm">
            <thead className="text-xs uppercase text-slate-500">
              <tr>
                <th className="py-2 pr-2">Glosa</th>
                <th className="py-2 pr-2">Proveedor</th>
                <th className="py-2 pr-2">Tipo documento</th>
                <th className="py-2 pr-2">N° documento</th>
                <th className="py-2 pr-2">Monto total</th>
                <th className="py-2" />
              </tr>
            </thead>
            <tbody>
              {items.map((row, index) => (
                <tr key={index} className="border-t border-slate-100">
                  <td className="py-2 pr-2">
                    <input
                      value={row.glosa}
                      onChange={(e) => updateItem(index, { glosa: e.target.value })}
                      placeholder="Ej: materiales"
                      className="w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm"
                    />
                  </td>
                  <td className="py-2 pr-2">
                    <input
                      value={row.proveedor}
                      onChange={(e) => updateItem(index, { proveedor: e.target.value })}
                      className="w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm"
                    />
                  </td>
                  <td className="py-2 pr-2">
                    <select
                      value={row.tipoDocumento}
                      onChange={(e) => updateItem(index, { tipoDocumento: e.target.value as ItemRow["tipoDocumento"] })}
                      className="w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm"
                    >
                      {Object.entries(documentTypeLabels).map(([value, label]) => (
                        <option key={value} value={value}>
                          {label}
                        </option>
                      ))}
                    </select>
                  </td>
                  <td className="py-2 pr-2">
                    <input
                      value={row.numeroDocumento}
                      onChange={(e) => updateItem(index, { numeroDocumento: e.target.value })}
                      onBlur={() => checkDuplicateForRow(index)}
                      className="w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm"
                    />
                  </td>
                  <td className="py-2 pr-2">
                    <input
                      type="number"
                      min="0"
                      step="1"
                      value={row.montoTotal}
                      onChange={(e) => updateItem(index, { montoTotal: e.target.value })}
                      className="w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm"
                    />
                  </td>
                  <td className="py-2 text-right">
                    {items.length > 1 && (
                      <button
                        type="button"
                        onClick={() => removeItem(index)}
                        className="text-sm text-red-600 hover:text-red-800"
                      >
                        Eliminar
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <button
          type="button"
          onClick={addItem}
          className="mt-3 rounded-md border border-slate-300 px-3 py-1.5 text-sm font-medium text-slate-700 hover:bg-slate-50"
        >
          + Agregar línea
        </button>

        <div className="mt-5 grid grid-cols-2 gap-4 border-t border-slate-100 pt-4">
          <div>
            <p className="text-xs uppercase text-slate-500">Total rendido</p>
            <p className="mt-1 text-lg font-semibold text-slate-900">{formatCurrency(totals.totalRendido)}</p>
          </div>
          <div>
            <p className="text-xs uppercase text-slate-500">Reembolso correspondiente</p>
            <p className="mt-1 text-lg font-semibold text-[#004b93]">{formatCurrency(totals.montoReembolso)}</p>
          </div>
        </div>
      </section>

      <section ref={firmaRef} className="scroll-mt-4 rounded-lg border border-slate-200 bg-white p-5 shadow-sm">
        <h2 className="text-lg font-semibold text-slate-900">Firma</h2>
        <div className="mt-4 max-w-xl">
          <SignaturePad onChange={setSignatureData} initialDataUrl={initial.signatureData} />
        </div>
      </section>

      <button
        type="button"
        onClick={handleSubmit}
        disabled={isPending}
        className="w-full rounded-md bg-slate-900 px-4 py-3 text-sm font-semibold text-white shadow-sm hover:bg-slate-700 disabled:opacity-60 sm:w-auto"
      >
        {isPending ? submittingLabel : submitLabel}
      </button>
    </div>
  );
}
