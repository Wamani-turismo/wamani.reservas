using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;
using Wamani.Reservas.Services;

namespace Wamani.Reservas.Pages.Travesias;

// EL OPERATIVO DE UNA SALIDA. La pantalla donde se trabaja todos los días.
//
// Arriba, el resumen de la gente anotada (los pasajeros se cargan en Reservas).
// Abajo los gastos, con los guías liberados y quién paga cada uno. Al pie, la
// rendición: cuánto puso cada uno y quién le tiene que pasar plata a quién.
public class OperativoModel : TravBase
{
    private readonly IWebHostEnvironment _env;
    public OperativoModel(AppDbContext db, IWebHostEnvironment env) : base(db) => _env = env;

    [BindProperty(SupportsGet = true)] public int Fid { get; set; }

    public TravFecha? Salida { get; set; }
    public TravTravesia Travesia { get; set; } = new();
    public List<TravGasto> Filas { get; set; } = new();
    public List<TravReserva> Anotados { get; set; } = new();
    public TravCalc.Rendicion Cuenta { get; set; } = new();

    public void OnGet()
    {
        // Si no vino salida, abre la primera que viene
        if (Fid <= 0)
        {
            var hoy = DateTime.Today;
            var prox = Db.TravFechas.Where(f => f.Fecha >= hoy).OrderBy(f => f.Fecha).FirstOrDefault()
                    ?? Db.TravFechas.OrderByDescending(f => f.Fecha).FirstOrDefault();
            Fid = prox?.Id ?? 0;
        }
        // ABRIR ESTA PANTALLA NO ESCRIBE NADA. Mientras no haya nadie anotado las
        // filas salen de la plantilla, armadas en memoria (ver TravBase.Proyectar).
        // La plata se congela al anotar la primera reserva, no al mirar.
        CargarTodo();
        Salida = Fechas.FirstOrDefault(f => f.Id == Fid);
        if (Salida == null) return;
        Travesia = Trav(Salida.TravesiaId);
        // Se lee por dia, igual que los costos de la travesia.
        Filas = FilasPorSalida.TryGetValue(Fid, out var filas) ? filas : new List<TravGasto>();
        Filas = Filas.OrderBy(g => GrupoDia.Rango(g.Grupo))
                     .ThenBy(g => g.Orden).ThenBy(g => g.Id).ToList();
        Anotados = Reservas.Where(r => r.FechaId == Fid).OrderBy(r => r.Id).ToList();
        var ids = Anotados.Select(r => r.Id).ToList();
        PaxCompletos = Db.TravPasajeros.Where(p => ids.Contains(p.ReservaId)).ToList()
                         .Count(p => p.Completo);
        Cuenta = R(Fid);
        Despegue = Desfasaje(Fid);
    }

    // Cuantos pasajeros de la salida tienen los datos que pide el seguro
    public int PaxCompletos { get; set; }

    // Cuanto se despego esta salida de los costos de la travesia. Solo puede
    // dar algo distinto de cero cuando ya hay gente anotada (o la salida esta
    // cerrada): sin nadie anotado se sincroniza sola al abrir la pantalla.
    public (int distintas, int faltan, int sobran) Despegue { get; set; }
    public bool SeSincronizaSola => Salida != null && Salida.EstaAbierta
                                 && Anotados.Count == 0;

    // Los grupos anotados, escritos como en el operativo de Wamani:
    // "Marcela Quispe (3) · Pedro Luna (2)"
    public string ListaDeGrupos()
        => string.Join(" · ", Anotados.Select(r => $"{r.Titular} ({r.Pax})"));

    // Lo que dice al lado del precio, para que se entienda que es ese numero.
    public string ComoSeCobra(TravGasto g) => g.Base switch
    {
        BaseCosto.Pax  => "por pasajero" + (g.Dias > 1 ? " por día" : ""),
        BaseCosto.Guia => "por guía" + (g.Dias > 1 ? " por día" : ""),
        _              => g.Dias > 1 ? "por unidad por día" : "por unidad",
    };

    public decimal TotalFila(TravGasto g) => TravCalc.Total(g, Cuenta.Pax, Cuenta.Guias);
    public int CantFila(TravGasto g) => TravCalc.Cantidad(g, Cuenta.Pax, Cuenta.Guias);
    public decimal PagadoFila(TravGasto g) => TravCalc.Pagado(g, Cuenta.Pax, Cuenta.Guias);

    // Cuantos pasajeros (o guias) de esta fila todavia no estan pagos. Es el dato
    // con el que se llama al proveedor: "te faltan pagar 4".
    public int FaltanFila(TravGasto g) => TravCalc.UnidadesQueFaltan(g, Cuenta.Pax, Cuenta.Guias);
    public int PagadosFila(TravGasto g) => TravCalc.UnidadesPagas(g, Cuenta.Pax, Cuenta.Guias);

    // Lo que dice la plantilla hoy, para comparar con lo cargado
    public decimal Teorico => Cuenta.Teorico;

    // ---------- GUARDAR EL OPERATIVO ----------
    //
    // Las listas llegan emparejadas por posición: cada fila aporta exactamente un
    // valor a cada lista. Los tildes van por un campo oculto que siempre manda
    // valor (un checkbox sin marcar no manda nada y correría todo un lugar).
    public async Task<IActionResult> OnPostGuardar(int fid, int guias, string? guiasManual,
        string? origGuias,
        List<int> gid, List<int> cid, List<string> orig, List<decimal> precio,
        List<int> cuantos, List<int> dias, List<int> liberados,
        List<string> paga, List<string> fuera, List<decimal> sena, List<decimal> saldo,
        List<string> fsena, List<string> fsaldo, List<string> pagado, List<string> nota)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });

        // EL CANDADO: las quince listas tienen que medir lo mismo. Si una llega
        // corta, los valores se corren un lugar y se guarda cualquier cosa, y el
        // sistema contesta "guardado". Antes quedaban afuera la nota y las dos
        // fechas de pago: con una nota de menos, las catorce notas se corrian una
        // fila y quedaban marcadas como propias de la salida (no las volvia a
        // pisar el molde nunca mas). Ahora se cuentan las quince, con la huella.
        var n = gid.Count;
        if (cid.Count != n || orig.Count != n || precio.Count != n || cuantos.Count != n ||
            dias.Count != n || liberados.Count != n || paga.Count != n || fuera.Count != n ||
            sena.Count != n || saldo.Count != n || pagado.Count != n ||
            nota.Count != n || fsena.Count != n || fsaldo.Count != n)
        {
            Aviso = "No se guardó nada: el formulario llegó incompleto.";
            return RedirectToPage(new { fid });
        }

        // DOS PERSONAS GUARDANDO A LA VEZ. Cada campo se escribe SOLO si lo cambio
        // quien esta guardando; si manda lo mismo que vio al abrir la pantalla, se
        // deja lo que haya en la base, que puede ser el trabajo del otro. Ver
        // Services/Huella.cs, que explica por que.
        var choques = 0;   // los dos tocaron el mismo campo: gana el ultimo, pero se avisa
        var ajenos  = 0;   // el otro cambio algo que yo no toque: se respeta

        // Cuantos guias van. Por defecto lo decide la regla (uno cada 6 pasajeros);
        // si lo ponen a mano, manda el numero que escribieron. Tambien con huella:
        // si no lo toque, no lo piso.
        var laFecha = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (laFecha != null)
        {
            // El numero que viaja en el formulario es el EFECTIVO (el de la regla
            // mientras no esten a mano), asi que no se puede comparar contra el
            // guardado. Se mira sola la huella: si no cambie ni el tilde ni el
            // numero, no piso nada y queda lo que haya puesto el otro.
            var hg = Huella.Separar(origGuias, 2);
            var envManual   = guiasManual == "1" ? "1" : "0";
            var cambieTilde = Huella.Cambio(envManual, hg[0]);
            var cambieNum   = Huella.Cambio(Huella.N(Math.Max(0, guias)), hg[1]);
            var otroTilde   = Huella.Cambio(Huella.S(laFecha.GuiasManual), hg[0]);
            var otroNum     = laFecha.GuiasManual
                              && Huella.Cambio(Huella.N(Math.Max(0, laFecha.Guias)), hg[1]);
            if (cambieTilde || cambieNum)
            {
                if (otroTilde || otroNum) choques++;
                laFecha.GuiasManual = envManual == "1";
                if (laFecha.GuiasManual) laFecha.Guias = Math.Max(0, guias);
            }
            else if (otroTilde || otroNum) ajenos++;
        }

        // Las filas pueden no existir todavia: mientras la salida no tiene gente,
        // el operativo se dibuja desde la plantilla y no hay nada guardado. Recien
        // ahora, que se esta guardando de verdad, se escriben.
        AsegurarOperativo(fid);

        var enBase = Db.TravGastos.Where(g => g.FechaId == fid).ToList();
        // Los costos de la travesia, para saber si la nota que escribieron es de
        // esta salida o es la misma que baja del molde (ver TravBase.NotaEsPropia).
        var molde = laFecha == null
            ? new List<TravCosto>()
            : Db.TravCostos.Where(c => c.TravesiaId == laFecha.TravesiaId).ToList();
        var tomadas = new HashSet<int>();
        for (var i = 0; i < n; i++)
        {
            // Por id cuando la fila ya existia; si vino en cero (fila dibujada
            // desde la plantilla) se la busca por el costo del que salio.
            var g = gid[i] > 0
                ? enBase.FirstOrDefault(x => x.Id == gid[i])
                : enBase.FirstOrDefault(x => cid[i] > 0 && x.CostoId == cid[i]
                                          && !tomadas.Contains(x.Id));
            if (g == null) continue;
            tomadas.Add(g.Id);

            // Lo que decia la fila cuando se dibujo esta pantalla.
            var h = Huella.Separar(orig.ElementAtOrDefault(i), Huella.CamposGasto);
            var toco = false;

            // enviado = lo que hay en la pantalla · hue = lo que vi al abrirla ·
            // act = lo que dice la base ahora (puede haberlo cambiado el otro).
            bool Tomar(string enviado, string hue, string act)
            {
                if (!Huella.Cambio(enviado, hue))
                {
                    if (Huella.Cambio(act, hue)) ajenos++;
                    return false;
                }
                if (Huella.Cambio(act, hue)) choques++;
                toco = true;
                return true;
            }

            if (Tomar(Huella.N(precio[i]), h[0], Huella.N(g.Precio)))
                g.Precio = precio[i];

            if (Tomar(Huella.N(Math.Max(0, cuantos[i])), h[1], Huella.N(g.Cuantos)))
                g.Cuantos = Math.Max(0, cuantos[i]);

            if (Tomar(Huella.N(Math.Max(1, dias[i])), h[2], Huella.N(g.Dias)))
                g.Dias = Math.Max(1, dias[i]);

            var libEnv = g.Base == BaseCosto.Guia ? Math.Max(0, liberados[i]) : 0;
            if (Tomar(Huella.N(libEnv), h[3], Huella.N(g.Liberados)))
                g.Liberados = libEnv;

            var pagaEnv = Socio.Valido(paga.ElementAtOrDefault(i));
            if (Tomar(Huella.T(pagaEnv), h[4], Huella.T(g.Paga)))
                g.Paga = pagaEnv;

            if (Tomar(Huella.S(Si(fuera, i)), h[5], Huella.S(g.FueraDelReparto)))
                g.FueraDelReparto = Si(fuera, i);

            if (Tomar(Huella.N(sena[i]), h[6], Huella.N(g.Sena)))
                g.Sena = sena[i];

            if (Tomar(Huella.N(saldo[i]), h[7], Huella.N(g.Saldo)))
                g.Saldo = saldo[i];

            if (Tomar(Huella.T(fsena.ElementAtOrDefault(i)), h[8], Huella.F(g.FechaSena)))
                g.FechaSena = Dia(fsena.ElementAtOrDefault(i));

            if (Tomar(Huella.T(fsaldo.ElementAtOrDefault(i)), h[9], Huella.F(g.FechaSaldo)))
                g.FechaSaldo = Dia(fsaldo.ElementAtOrDefault(i));

            if (Tomar(Huella.S(Si(pagado, i)), h[10], Huella.S(g.Pagado)))
                g.Pagado = Si(pagado, i);

            var notaEnv = string.IsNullOrWhiteSpace(nota.ElementAtOrDefault(i))
                          ? null : nota[i]!.Trim();
            if (Tomar(Huella.T(notaEnv), h[11], Huella.T(g.Nota)))
            {
                g.Nota = notaEnv;
                // Si escribieron algo distinto a lo que dice el molde, la nota es de
                // esta salida y no la pisa nadie. Si dejaron lo mismo (o la borraron),
                // la fila sigue al molde y se actualiza sola cuando se corrigen los costos.
                g.NotaPropia = NotaEsPropia(g.Nota, molde.FirstOrDefault(c => c.Id == g.CostoId));
            }

            // Los comprobantes del pago: se suman a los que ya tenia la fila,
            // igual que en el operativo de Wamani. Nunca pisan los del otro.
            var antes = g.Comprobante;
            g.Comprobante = await GuardarArchivosAsync($"comp_{g.Id}", g.Comprobante);
            if (!string.Equals(antes, g.Comprobante, StringComparison.Ordinal)) toco = true;

            // La firma se pone SOLO en las filas que de verdad cambiaron. Antes se
            // firmaban las veinte en cada guardado y "quien cargo que" decia siempre
            // el ultimo que apreto Guardar, tocara lo que tocara.
            if (toco) Firmar(g);
        }
        Db.SaveChanges();

        Aviso = "Operativo guardado."
              + (ajenos  > 0 ? $" Mientras tanto otra persona cambió {ajenos} dato(s): quedaron como los dejó." : "")
              + (choques > 0 ? $" OJO: en {choques} dato(s) los dos escribieron encima al mismo tiempo y quedó lo tuyo. Mirá la firma ✎ de esas filas." : "");
        return RedirectToPage(new { fid });
    }

    // Guarda los archivos que vinieron en ese campo y los agrega a los que ya
    // estaban (asi un gasto puede tener dos o tres comprobantes).
    private async Task<string?> GuardarArchivosAsync(string campo, string? actual)
    {
        var archivos = Request.Form.Files.GetFiles(campo);
        if (archivos == null || archivos.Count == 0) return actual;
        var carpeta = Wamani.Reservas.Services.Comprobantes.Carpeta(_env);
        return await Wamani.Reservas.Services.Adjuntos.AgregarAsync(archivos, carpeta, actual);
    }

    // TRAER LOS PRECIOS DE LOS COSTOS a esta salida. Es el boton del cartel que
    // aparece cuando la salida ya tiene gente anotada y por eso no se sincroniza
    // sola. Pisa solo las filas que todavia no tienen plata encima.
    public IActionResult OnPostTraerPrecios(int fid)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        AsegurarOperativo(fid);
        var (precios, nuevas, sacadas) = TraerPrecios(fid, borrarLasQueNoEstan: true);
        var partes = new List<string>();
        if (precios > 0) partes.Add($"{precios} precio(s) corregido(s)");
        if (nuevas  > 0) partes.Add($"{nuevas} fila(s) nueva(s)");
        if (sacadas > 0) partes.Add($"{sacadas} fila(s) que ya no estaba(n) en los costos");
        Aviso = partes.Count == 0
            ? "El operativo ya estaba igual que los costos de la travesia."
            : "Se trajo de los costos: " + string.Join(", ", partes)
            + ". Las filas con plata quedaron como estaban, y las notas escritas en esta salida tambien.";
        return RedirectToPage(new { fid });
    }

    // Borrar una fila del operativo de ESTA salida. No toca la plantilla de
    // costos de la travesia: la fila vuelve con "Rehacer desde la plantilla".
    public IActionResult OnPostBorrarGasto(int fid, int id)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        if (id <= 0)
        {
            // Fila dibujada desde la plantilla: en esta salida todavia no existe.
            Aviso = "Esta salida todavía no tiene nadie anotado, así que sigue los "
                  + "costos de la travesía: la fila se saca desde Costos.";
            return RedirectToPage(new { fid });
        }
        var g = Db.TravGastos.FirstOrDefault(x => x.Id == id && x.FechaId == fid);
        if (g != null)
        {
            Db.TravGastos.Remove(g);
            Db.SaveChanges();
            Aviso = $"Se borró «{g.Nombre}» de esta salida.";
        }
        return RedirectToPage(new { fid });
    }

    // ---------- LA GENTE ----------
    // ---------- CERRAR Y LIQUIDAR ----------
    //
    // Son DOS momentos, igual que seña y saldo:
    //   Cerrar    congela el número y lo manda a Compromisos. Recién acá
    //             Rentabilidad suma el 50 % de cada uno.
    //   Liquidar  es cuando la plata cambia de mano de verdad y entra a la caja.
    public IActionResult OnPostCerrar(int fid)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        // Al cerrar queda la foto: si las filas nunca se guardaron, se guardan ahora.
        AsegurarOperativo(fid);
        CargarTodo();
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (f == null) return RedirectToPage(new { fid });

        var r = R(fid);
        f.Estado       = TravFecha.Cerrada;
        f.CerradaEl    = DateTime.Today;
        f.RendIngresos = r.Ingresos;
        f.RendGastos   = r.Gastos;
        f.RendCadaUno  = r.CadaUno;
        f.RendAjuste   = r.Ajuste;
        Db.SaveChanges();
        Aviso = "Salida cerrada: el número quedó congelado y la rendición pasó a Compromisos.";
        return RedirectToPage(new { fid });
    }

    public IActionResult OnPostReabrir(int fid)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (f == null) return RedirectToPage(new { fid });
        f.Estado = TravFecha.Abierta;
        f.CerradaEl = null;
        f.RendIngresos = f.RendGastos = f.RendCadaUno = f.RendAjuste = 0m;
        Db.TravLiquidaciones.RemoveRange(Db.TravLiquidaciones.Where(l => l.FechaId == fid));
        Db.SaveChanges();
        Aviso = "Salida reabierta. La rendición se deshizo.";
        return RedirectToPage(new { fid });
    }

    public IActionResult OnPostLiquidar(int fid, DateTime fecha)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (f == null || f.Estado != TravFecha.Cerrada) return RedirectToPage(new { fid });

        Db.TravLiquidaciones.Add(new TravLiquidacion
        {
            FechaId = fid,
            Fecha = fecha == default ? DateTime.Today : fecha.Date,
            Monto = f.RendAjuste
        });
        f.Estado = TravFecha.Liquidada;
        Db.SaveChanges();
        Aviso = "Rendición liquidada: la plata entró a la caja de travesías.";
        return RedirectToPage(new { fid });
    }

    // Vuelve a copiar la plantilla, SIN pisar lo que ya tiene plata o tildes
    public IActionResult OnPostRehacer(int fid)
    {
        if (!PuedeEditar) return RedirectToPage(new { fid });
        var f = Db.TravFechas.FirstOrDefault(x => x.Id == fid);
        if (f == null) return RedirectToPage(new { fid });

        var viejas = Db.TravGastos.Where(g => g.FechaId == fid).ToList();
        // Lo que se respeta: la plata, los guias liberados y la nota escrita EN ESTA
        // SALIDA. La nota que bajo del molde no cuenta — si contara, rehacer no la
        // volveria a leer nunca y es justo lo que se vino a arreglar.
        var tocadas = viejas.Where(g => g.Pagado || g.Sena != 0 || g.Saldo != 0
                                     || g.Liberados > 0
                                     || g.NotaPropia).ToList();

        Db.TravGastos.RemoveRange(viejas.Except(tocadas));
        Db.SaveChanges();

        // LAS FILAS SE EMPAREJAN POR EL NUMERO DE LA FILA DE COSTO, no por el
        // nombre. Antes iba por nombre y si el molde tenia dos filas que se
        // llamaban igual (dos "Almuerzo en marcha", dos "Hospedaje") alcanzaba con
        // que se respetara una para que la otra nunca se volviera a agregar: la
        // fila desaparecia del operativo y su costo se iba de la cuenta.
        // El resto del modulo ya empareja por CostoId; este era el unico que no.
        // El nombre queda solo para las filas viejas, de cuando no habia CostoId.
        var yaEstan = tocadas.Where(g => g.CostoId > 0).Select(g => g.CostoId).ToHashSet();
        var porNombre = tocadas.Where(g => g.CostoId == 0).Select(g => g.Nombre).ToHashSet();
        var plantilla = Db.TravCostos.Where(c => c.TravesiaId == f.TravesiaId)
                                     .OrderBy(c => c.Orden).ToList();
        foreach (var c in plantilla.Where(c => !yaEstan.Contains(c.Id)
                                            && !porNombre.Contains(c.Nombre)))
            Db.TravGastos.Add(TravCalc.DesdePlantilla(c, fid));
        Db.SaveChanges();

        Aviso = tocadas.Count == 0
            ? "Operativo rehecho desde la plantilla."
            : $"Operativo rehecho. Se respetaron {tocadas.Count} fila(s) con plata, guías liberados o una nota propia de esta salida.";
        return RedirectToPage(new { fid });
    }

    private static bool Si(List<string> l, int i)
    {
        var v = l.ElementAtOrDefault(i);
        return v == "1" || v == "true" || v == "on";
    }

    private static DateTime? Dia(string? s)
        => DateTime.TryParse(s, out var d) ? d.Date : null;
}
