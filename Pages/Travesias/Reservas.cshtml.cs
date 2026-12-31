using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;
using Wamani.Reservas.Services;

namespace Wamani.Reservas.Pages.Travesias;

// LAS RESERVAS DE LAS TRAVESIAS.
//
// Aca se anota la gente. Antes esto vivia dentro del operativo y lo hacia
// larguisimo: el operativo es la salida (gastos, proveedores, rendicion) y
// las reservas son las personas. Son dos cosas distintas.
//
// De cada pasajero se guardan los datos que pide el SEGURO: nombre completo,
// documento y fecha de nacimiento. Si falta alguno, la fila avisa en rojo.
// Y de cada grupo se puede bajar el comprobante de reserva, el mismo PDF que
// reciben los clientes de Wamani.
public class ReservasModel : TravBase
{
    private readonly IWebHostEnvironment _env;
    public ReservasModel(AppDbContext db, IWebHostEnvironment env) : base(db) => _env = env;

    // Filtro: 0 = todas las salidas
    [BindProperty(SupportsGet = true)] public int Fid { get; set; }

    // Que ficha queda abierta al volver (la que se acaba de cargar)
    [BindProperty(SupportsGet = true)] public int Abrir { get; set; }

    public List<TravPasajero> Pasajeros { get; set; } = new();

    public void OnGet()
    {
        CargarTodo();
        Pasajeros = Db.TravPasajeros.OrderBy(p => p.Id).ToList();
    }

    // ---------- atajos para la vista ----------
    // Con una salida elegida se muestra esa. Sin filtro se muestran solo las que
    // TIENEN gente: si no, la pagina se hace larguisima con salidas vacias.
    public List<TravFecha> SalidasAMostrar()
        => Fid > 0
            ? Fechas.Where(f => f.Id == Fid).ToList()
            : Fechas.Where(f => Reservas.Any(r => r.FechaId == f.Id)).ToList();

    // Las que todavia no tienen a nadie
    public int SalidasVacias() => Fechas.Count(f => !Reservas.Any(r => r.FechaId == f.Id));

    public List<TravReserva> GruposDe(int fechaId)
        => Reservas.Where(r => r.FechaId == fechaId).OrderBy(r => r.Id).ToList();

    public List<TravPasajero> PaxDe(int reservaId)
        => Pasajeros.Where(p => p.ReservaId == reservaId).ToList();

    public List<TravPago> PagosDe(int reservaId)
        => Pagos.Where(p => p.ReservaId == reservaId).OrderBy(p => p.Fecha).ToList();

    public decimal CobradoDe(int reservaId) => PagosDe(reservaId).Sum(p => p.Monto);

    // LAS SALIDAS A LAS QUE SE PUEDE MOVER UN GRUPO: las de la misma travesía que
    // siguen abiertas, más la suya propia (para que el desplegable siempre muestre
    // dónde está hoy, aunque esa salida ya esté cerrada). A otra travesía no se
    // mueve: el precio y el operativo son otros, eso se carga de nuevo.
    public List<TravFecha> SalidasParaMover(TravFecha laSuya)
        => Fechas.Where(f => f.Id == laSuya.Id
                          || (f.TravesiaId == laSuya.TravesiaId && f.EstaAbierta))
                 .OrderBy(f => f.Fecha)
                 .ToList();

    // Cuantos pasajeros de ese grupo estan listos para el seguro
    public int CompletosDe(int reservaId) => PaxDe(reservaId).Count(p => p.Completo);

    public string Fecha(DateTime? d) => d.HasValue ? d.Value.ToString("yyyy-MM-dd") : "";

    // ---------- ANOTAR UN GRUPO ----------
    //
    // Entra TODO de una: el grupo, cada pasajero con su documento y su fecha de
    // nacimiento, y la sena. Al terminar la ficha ya esta hecha y el comprobante
    // listo para mandar. Antes habia que cargarlo en tres pasos y era un embole.
    public async Task<IActionResult> OnPostAnotar(int fechaId, string titular, int pax, decimal precioPP,
                                      string quien, string? telefono, string? email, string? nota,
                                      List<string> pnombre, List<string> pdni, List<string> pnac,
                                      decimal sena, DateTime senaFecha, string? senaQuien)
    {
        if (!PuedeEditar) return Volver();
        if (string.IsNullOrWhiteSpace(titular)) { Aviso = "Poné el nombre del titular."; return Volver(); }

        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fechaId);
        if (f == null) { Aviso = "Elegí la salida."; return Volver(); }
        if (precioPP <= 0)
            precioPP = Db.TravTravesias.FirstOrDefault(t => t.Id == f.TravesiaId)?.Precio ?? 0m;

        var cuantos = Math.Max(1, pax);
        var r = new TravReserva
        {
            FechaId = fechaId,
            Titular = titular.Trim(),
            Pax = cuantos,
            PrecioPorPersona = precioPP,
            Quien = Socio.Valido(quien),
            Telefono = Limpio(telefono),
            Email = Limpio(email),
            Nota = Limpio(nota),
            Creada = DateTime.Today
        };
        // Si es la PRIMERA reserva de esta salida, el operativo se congela acá:
        // de ahora en más lo que se le cobró al pasajero no se mueve más, aunque
        // después cambien los costos de la travesía. Antes esto pasaba al abrir la
        // pantalla del operativo, que era un GET que escribía. Ver TravBase.
        var esLaPrimera = !Db.TravReservas.Any(x => x.FechaId == fechaId);

        Firmar(r);
        Db.TravReservas.Add(r);
        Db.SaveChanges();

        if (esLaPrimera) CongelarOperativo(fechaId);

        // Los pasajeros llegan emparejados por posicion: una fila por persona.
        // Si alguna vino vacia igual se crea, para que la ficha tenga el lugar
        // y se vea en rojo lo que falta.
        var filas = Math.Max(pnombre.Count, cuantos);
        var cargados = 0;
        for (var i = 0; i < filas; i++)
        {
            var nom = i < pnombre.Count ? (pnombre[i] ?? "").Trim() : "";
            var doc = i < pdni.Count ? Limpio(pdni[i]) : null;
            var nac = i < pnac.Count ? ADia(pnac[i]) : null;

            // La primera fila es el titular aunque no la hayan escrito
            if (nom.Length == 0 && i == 0) nom = r.Titular;
            if (nom.Length == 0 && doc == null && nac == null && i >= cuantos) continue;
            if (nom.Length == 0) nom = "(sin nombre)";

            Db.TravPasajeros.Add(new TravPasajero
            {
                ReservaId = r.Id,
                NombreCompleto = nom,
                Dni = doc,
                FechaNacimiento = nac,
                Telefono = i == 0 ? r.Telefono : null
            });
            cargados++;
        }

        // La sena, si ya la pago
        if (sena > 0)
        {
            var laSena = new TravPago
            {
                ReservaId = r.Id,
                Tipo = "Seña",
                Monto = sena,
                Fecha = senaFecha == default ? DateTime.Today : senaFecha.Date,
                Quien = Socio.Valido(senaQuien),
                // El comprobante que mandó el cliente, igual que en la reserva de Wamani
                Comprobante = await GuardarArchivosAsync("senaArchivo", null)
            };
            Firmar(laSena);
            Db.TravPagos.Add(laSena);
        }
        Db.SaveChanges();

        var falta = Db.TravPasajeros.Where(p => p.ReservaId == r.Id).ToList().Count(p => !p.Completo);
        Aviso = falta == 0
            ? $"{r.Titular}: ficha lista. Ya podés bajar el comprobante."
            : $"{r.Titular}: ficha creada. Faltan el documento o la fecha de nacimiento de {falta} pasajero(s).";

        // Vuelve a esa salida y con la ficha abierta
        return RedirectToPage(new { fid = fechaId, abrir = r.Id });
    }

    // ---------- EDITAR EL GRUPO ----------
    //
    // Acá adentro también se le CAMBIA LA FECHA al grupo. Se pasa entero: los
    // pasajeros y los cobros viajan con la reserva, con sus fechas y sus
    // comprobantes. Antes no había forma de moverlo y había que borrar la reserva
    // y cargarla de nuevo, y al borrarla se iban también todos sus cobros.
    public IActionResult OnPostGrupo(int id, string titular, int pax, decimal precioPP,
                                     string quien, string? telefono, string? email, string? nota,
                                     int fechaId)
    {
        if (!PuedeEditar) return Volver();
        var r = Db.TravReservas.FirstOrDefault(x => x.Id == id);
        if (r == null) return Volver();

        if (!string.IsNullOrWhiteSpace(titular)) r.Titular = titular.Trim();
        r.Pax = Math.Max(1, pax);
        if (precioPP > 0) r.PrecioPorPersona = precioPP;
        r.Quien = Socio.Valido(quien);
        r.Telefono = Limpio(telefono);
        r.Email = Limpio(email);
        r.Nota = Limpio(nota);

        var mudanza = Mover(r, fechaId);

        Firmar(r);
        Db.SaveChanges();

        // La salida nueva puede estar estrenando gente: ahí se le congela el
        // operativo, igual que cuando entra la primera reserva (ver TravBase).
        if (mudanza.Congelar) CongelarOperativo(r.FechaId);

        Aviso = "Grupo guardado." + (mudanza.Aviso.Length > 0 ? " " + mudanza.Aviso : "");

        // Si se mudó y la pantalla estaba filtrada por la salida vieja, el grupo ya
        // no está ahí: se va a la nueva, con la ficha abierta.
        if (Fid > 0 && Fid != r.FechaId)
            return RedirectToPage(new { fid = r.FechaId, abrir = r.Id });
        return Volver();
    }

    // CAMBIARLE LA SALIDA A UNA RESERVA. Devuelve qué pasó, en castellano, y si hay
    // que congelar el operativo de la salida nueva.
    //
    // Sólo entre salidas ABIERTAS de la MISMA travesía: una salida cerrada tiene la
    // rendición congelada y acordada con Canuto, y moverle gente la cambiaría por
    // atrás. A otra travesía tampoco, porque el precio y el operativo son otros.
    private (bool Congelar, string Aviso) Mover(TravReserva r, int fechaId)
    {
        if (fechaId <= 0 || fechaId == r.FechaId) return (false, "");

        var vieja = Db.TravFechas.FirstOrDefault(x => x.Id == r.FechaId);
        var nueva = Db.TravFechas.FirstOrDefault(x => x.Id == fechaId);
        if (vieja == null || nueva == null) return (false, "");

        if (nueva.TravesiaId != vieja.TravesiaId)
            return (false, "La fecha no se cambió: esa salida es de otra travesía.");
        if (!vieja.EstaAbierta)
            return (false, $"La fecha no se cambió: la salida del "
                         + $"{vieja.Fecha:dd/MM/yyyy} está {vieja.Estado.ToLower()}.");
        if (!nueva.EstaAbierta)
            return (false, $"La fecha no se cambió: la salida del "
                         + $"{nueva.Fecha:dd/MM/yyyy} está {nueva.Estado.ToLower()}.");

        var estrena = !Db.TravReservas.Any(x => x.FechaId == fechaId);
        var cobros  = Db.TravPagos.Count(p => p.ReservaId == r.Id);
        r.FechaId = fechaId;

        var cuenta = cobros == 0
            ? "sin cobros cargados"
            : cobros == 1 ? "con su cobro" : $"con sus {cobros} cobros";
        return (estrena, $"Se pasó de la salida del {vieja.Fecha:dd/MM/yyyy} a la del "
                       + $"{nueva.Fecha:dd/MM/yyyy}, con los pasajeros y {cuenta}.");
    }

    // La nota de una reserva: la ventanita del boton 📋, igual que en el operativo.
    public IActionResult OnPostNota(int id, string? nota)
    {
        if (!PuedeEditar) return Volver();
        var r = Db.TravReservas.FirstOrDefault(x => x.Id == id);
        if (r == null) return Volver();
        var t = (nota ?? "").Trim();
        if (t.Length > 300) t = t.Substring(0, 300);
        r.Nota = t.Length == 0 ? null : t;
        Db.SaveChanges();
        Aviso = "Nota guardada.";
        return Volver();
    }

    public IActionResult OnPostBorrarReserva(int id)
    {
        if (!PuedeEditar) return Volver();
        var r = Db.TravReservas.FirstOrDefault(x => x.Id == id);
        if (r != null)
        {
            Db.TravPagos.RemoveRange(Db.TravPagos.Where(p => p.ReservaId == id));
            Db.TravPasajeros.RemoveRange(Db.TravPasajeros.Where(p => p.ReservaId == id));
            Db.TravReservas.Remove(r);
            Db.SaveChanges();
            Aviso = "Reserva borrada.";
        }
        return Volver();
    }

    // ---------- LOS PASAJEROS ----------
    //
    // Las listas llegan emparejadas por posicion: cada fila aporta exactamente
    // un valor a cada lista. Las fechas vienen como texto y se parsean a mano,
    // que es mas seguro que confiar en el modelo.
    public IActionResult OnPostPasajeros(List<int> pid, List<string> porig, List<string> nombre,
                                         List<string> dni, List<string> nac, List<string> tel)
    {
        if (!PuedeEditar) return Volver();

        var n = pid.Count;
        if (nombre.Count != n || dni.Count != n || nac.Count != n || tel.Count != n ||
            porig.Count != n)
        {
            Aviso = "No se guardó: los datos llegaron incompletos. Probá de nuevo.";
            return Volver();
        }

        // Esta pantalla manda TODOS los pasajeros de la salida juntos, toques uno
        // o ninguno. Si mientras tanto cargó otra persona, se respeta lo suyo: sólo
        // se escribe el dato que de verdad cambió quien está guardando.
        // Ver Services/Huella.cs.
        var ajenos = 0;
        for (var i = 0; i < n; i++)
        {
            var p = Db.TravPasajeros.FirstOrDefault(x => x.Id == pid[i]);
            if (p == null) continue;

            var h = Huella.Separar(porig.ElementAtOrDefault(i), Huella.CamposPasajero);
            bool Tomar(string enviado, string hue, string act)
            {
                if (!Huella.Cambio(enviado, hue))
                {
                    if (Huella.Cambio(act, hue)) ajenos++;
                    return false;
                }
                return true;
            }

            var nom = (nombre[i] ?? "").Trim();
            if (nom.Length > 0 && Tomar(Huella.T(nom), h[0], Huella.T(p.NombreCompleto)))
                p.NombreCompleto = nom;

            var dniEnv = Limpio(dni[i]);
            if (Tomar(Huella.T(dniEnv), h[1], Huella.T(p.Dni))) p.Dni = dniEnv;

            if (Tomar(Huella.T(nac[i]), h[2], Huella.F(p.FechaNacimiento)))
                p.FechaNacimiento = ADia(nac[i]);

            var telEnv = Limpio(tel[i]);
            if (Tomar(Huella.T(telEnv), h[3], Huella.T(p.Telefono))) p.Telefono = telEnv;
        }
        Db.SaveChanges();
        Aviso = "Pasajeros guardados."
              + (ajenos > 0 ? $" Mientras tanto otra persona cargó {ajenos} dato(s): quedaron como los dejó." : "");
        return Volver();
    }

    public IActionResult OnPostSumarPasajero(int id, string nombre, string? dni,
                                             string? nac, string? tel)
    {
        if (!PuedeEditar) return Volver();
        if (string.IsNullOrWhiteSpace(nombre)) { Aviso = "Poné el nombre del pasajero."; return Volver(); }
        if (!Db.TravReservas.Any(r => r.Id == id)) return Volver();

        Db.TravPasajeros.Add(new TravPasajero
        {
            ReservaId = id,
            NombreCompleto = nombre.Trim(),
            Dni = Limpio(dni),
            FechaNacimiento = ADia(nac),
            Telefono = Limpio(tel)
        });
        Db.SaveChanges();
        Aviso = "Pasajero agregado.";
        return Volver();
    }

    public IActionResult OnPostBorrarPasajero(int id)
    {
        if (!PuedeEditar) return Volver();
        var p = Db.TravPasajeros.FirstOrDefault(x => x.Id == id);
        if (p != null) { Db.TravPasajeros.Remove(p); Db.SaveChanges(); }
        return Volver();
    }

    // ---------- LOS COBROS ----------
    public async Task<IActionResult> OnPostCobrar(int reservaId, string tipo, decimal monto,
                                                 DateTime fecha, string quien)
    {
        if (!PuedeEditar) return Volver();
        if (monto == 0) return Volver();
        var cobro = new TravPago
        {
            ReservaId = reservaId,
            Tipo = string.IsNullOrWhiteSpace(tipo) ? "Seña" : tipo,
            Monto = monto,
            Fecha = fecha == default ? DateTime.Today : fecha.Date,
            Quien = Socio.Valido(quien),
            Comprobante = await GuardarArchivosAsync("pagoArchivo", null)
        };
        // El cobro queda firmado con quien lo cargó, igual que las reservas y los
        // costos: es la plata que entra y la cargamos los dos.
        Firmar(cobro);
        Db.TravPagos.Add(cobro);
        Db.SaveChanges();

        // UN MONTO NEGATIVO ES UNA DEVOLUCION. Se acepta —sirve para registrar la
        // plata que se le devolvio al cliente— pero no se guarda en silencio como
        // si fuera un cobro mas: lo dice el aviso, y en la lista el renglon se ve
        // distinto.
        Aviso = monto < 0
            ? $"Devolución anotada: salieron {Money(-monto)} de la cuenta de {cobro.Quien}. "
              + "Queda como un renglón en negativo y sube lo que falta cobrar de esta reserva."
            : "Cobro anotado.";
        return Volver();
    }

    public IActionResult OnPostBorrarPago(int id)
    {
        if (!PuedeEditar) return Volver();
        var p = Db.TravPagos.FirstOrDefault(x => x.Id == id);
        if (p != null) { Db.TravPagos.Remove(p); Db.SaveChanges(); }
        return Volver();
    }

    // ---------- EL COMPROBANTE ----------
    //
    // Es el MISMO comprobante que reciben los clientes de Wamani: se arma una
    // reserva en memoria con los datos del grupo y se la manda al generador de
    // siempre. No se guarda nada en las tablas de Wamani.
    public IActionResult OnGetPdf(int id)
    {
        var r = Db.TravReservas.FirstOrDefault(x => x.Id == id);
        if (r == null) return RedirectToPage();

        var f = Db.TravFechas.FirstOrDefault(x => x.Id == r.FechaId);
        if (f == null) return RedirectToPage();
        var t = Db.TravTravesias.FirstOrDefault(x => x.Id == f.TravesiaId) ?? new TravTravesia();

        var pagos = Db.TravPagos.Where(p => p.ReservaId == id).OrderBy(p => p.Fecha).ToList();
        var esSena = pagos.Where(p => (p.Tipo ?? "").StartsWith("Se", StringComparison.OrdinalIgnoreCase)).ToList();
        var resto = pagos.Except(esSena).ToList();
        var sena = esSena.Sum(p => p.Monto);
        var saldo = resto.Sum(p => p.Monto);

        var falsa = new Reserva
        {
            Excursion = t.Nombre,
            EsTravesia = true,
            NombreCliente = r.Titular,
            CantidadPersonas = Math.Max(1, r.Pax),
            PrecioPorPersona = r.PrecioPorPersona,
            FechaDesde = f.Fecha.Date,
            FechaHasta = f.Fecha.Date.AddDays(Math.Max(1, t.Dias) - 1),
            Telefono = r.Telefono,
            Email = r.Email,
            SenaMonto = sena > 0 ? sena : (decimal?)null,
            SenaFecha = esSena.Count > 0 ? esSena[0].Fecha : (DateTime?)null,
            SaldoMonto = saldo > 0 ? saldo : (decimal?)null,
            SaldoFecha = resto.Count > 0 ? resto[resto.Count - 1].Fecha : (DateTime?)null
        };

        var lista = Db.TravPasajeros.Where(p => p.ReservaId == id).OrderBy(p => p.Id)
            .Select(p => new Pasajero
            {
                NombreCompleto = p.NombreCompleto,
                Dni = p.Dni,
                FechaNacimiento = p.FechaNacimiento,
                Telefono = p.Telefono
            }).ToList();

        var logo = Path.Combine(_env.WebRootPath, "logo", "logo-pdf.png");
        var montanas = Path.Combine(_env.WebRootPath, "logo", "pdf-montanas.png");
        var pdf = Wamani.Reservas.Services.ReservaPdf.Generar(falsa, lista, null, logo, montanas);

        var nombre = $"Reserva - {Limpiar(r.Titular)} - {f.Fecha:dd-MM-yyyy}.pdf";
        return File(pdf, "application/pdf", nombre);
    }

    // Guarda los archivos que vinieron en ese campo y los agrega a los que ya
    // habia. Es el mismo servicio que usan las reservas y el operativo de Wamani.
    private async Task<string?> GuardarArchivosAsync(string campo, string? actual)
    {
        var archivos = Request.Form.Files.GetFiles(campo);
        if (archivos == null || archivos.Count == 0) return actual;
        var carpeta = Wamani.Reservas.Services.Comprobantes.Carpeta(_env);
        return await Wamani.Reservas.Services.Adjuntos.AgregarAsync(archivos, carpeta, actual);
    }

    // ---------- ayudas ----------
    private IActionResult Volver() => RedirectToPage(new { fid = Fid, abrir = Abrir });

    private static string? Limpio(string? s)
        => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static DateTime? ADia(string? s)
        => DateTime.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd",
               CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
           ? d.Date : (DateTime?)null;

    private static string Limpiar(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, ' ');
        return s.Trim();
    }
}
