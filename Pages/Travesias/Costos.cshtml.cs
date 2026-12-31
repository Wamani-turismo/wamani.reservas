using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;
using Wamani.Reservas.Services;

namespace Wamani.Reservas.Pages.Travesias;

// LOS COSTOS DE UNA TRAVESÍA: la plantilla.
//
// Esto es el molde. Cambiar un precio acá NO toca las salidas que ya tienen el
// operativo abierto — esas quedaron congeladas con el precio del día que se
// abrieron, igual que en el resto del sistema.
public class CostosModel : TravBase
{
    public CostosModel(AppDbContext db) : base(db) { }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    // Con cuánta gente simular, para ver el costo y la ganancia al instante
    [BindProperty(SupportsGet = true)] public int Simular { get; set; }

    public TravTravesia Actual { get; set; } = new();
    public List<TravCosto> Filas { get; set; } = new();
    [BindProperty(SupportsGet = true)] public int Guias { get; set; } = 1;

    public void OnGet()
    {
        CargarTodo();
        if (Travesias.Count == 0) return;
        if (Id <= 0 || !Travesias.Any(t => t.Id == Id)) Id = Travesias[0].Id;
        Actual = Trav(Id);
        // Se lee por dia: dia 1, dia 2... y abajo los gastos del guia y los seguros.
        Filas = Costos.Where(c => c.TravesiaId == Id)
                      .OrderBy(c => GrupoDia.Rango(c.Grupo))
                      .ThenBy(c => c.Orden).ThenBy(c => c.Id).ToList();
        if (Simular <= 0) Simular = Math.Max(1, Actual.Minimo);
        // Los guias los pone Lautaro. La regla de uno cada 6 es el valor con el
        // que arranca, nada mas.
        if (Guias <= 0) Guias = TravCalc.GuiasSugeridos(Simular);
    }

    // Cuantas salidas de esta travesia siguen abiertas (son las que se pueden tocar)
    public int SalidasAbiertas => Fechas.Count(f => f.TravesiaId == Id && f.EstaAbierta);

    // Los que todavia no tienen dia: hay que elegirselo a mano.
    public int SinDia => Filas.Count(c => c.Grupo == GrupoDia.SinDia);

    // NOMBRES REPETIDOS. Dos filas que se llaman igual no rompen ninguna cuenta,
    // pero se leen mal en el operativo y en Teorica vs real (ahi las filas viejas,
    // las que no tienen numero de costo, se emparejan por nombre). Conviene
    // ponerles el dia adelante: "Dia 2 · Almuerzo en marcha".
    public List<string> NombresRepetidos()
        => Filas.Where(c => !string.IsNullOrWhiteSpace(c.Nombre))
                .GroupBy(c => c.Nombre.Trim().ToLowerInvariant())
                .Where(g => g.Count() > 1)
                .Select(g => g.First().Nombre.Trim())
                .OrderBy(s => s)
                .ToList();

    public decimal TotalFila(TravCosto c) => TravCalc.Total(c, Simular, Guias);
    public int CantFila(TravCosto c) => TravCalc.Cantidad(c, Simular, Guias);
    public decimal CostoTotal => Filas.Sum(TotalFila);
    public decimal Vendido => Simular * Actual.Precio;
    public decimal Ganancia => Vendido - CostoTotal;

    // Con cuánta gente la travesía deja de perder plata. En cada escalón se usan
    // los guías que mandaría la regla para esa cantidad de gente, igual que la
    // misma cuenta en Rentabilidad: el número no depende de los guías que haya
    // puestos en pantalla. (Esta copia hoy no la usa nadie —el simulador se mudó
    // a Rentabilidad— pero se corrige igual para que las dos digan lo mismo.)
    public int ParaEmpatar()
    {
        if (Actual.Precio <= 0) return 0;
        for (var n = 1; n <= 60; n++)
            if (n * Actual.Precio
                - Filas.Sum(c => TravCalc.Total(c, n, TravCalc.GuiasSugeridos(n))) >= 0) return n;
        return 0;
    }

    public IActionResult OnPostGuardar(int id, List<int> fid, List<string> nombre,
        List<string> grupo, List<string> bas, List<string> orig, List<decimal> precio,
        List<int> cuantos, List<int> dias, List<int> liberados, List<string> nota)
    {
        if (!PuedeEditar) return RedirectToPage(new { id });

        // Las listas vienen emparejadas por posición: una fila aporta un valor a
        // cada una. Si no coinciden, no se guarda nada antes que guardar mal.
        // Se cuentan las DIEZ (las nueve de siempre más la huella). Antes quedaban
        // afuera «bas» (para quién es la fila, o sea lo que decide toda la cuenta),
        // el día, la nota y los guías liberados: con un «bas» de menos, cada fila
        // de pasajeros pasaba a ser de guías y al revés, el costo por pasajero se
        // duplicaba y eso se volcaba a todas las salidas abiertas — diciendo
        // «Costos guardados».
        var n = fid.Count;
        if (nombre.Count != n || precio.Count != n || cuantos.Count != n || dias.Count != n ||
            grupo.Count != n || bas.Count != n || liberados.Count != n || nota.Count != n ||
            orig.Count != n)
        {
            Aviso = "No se guardó: el formulario llegó incompleto.";
            return RedirectToPage(new { id });
        }

        // DOS PERSONAS GUARDANDO A LA VEZ: cada campo se escribe sólo si lo cambió
        // quien está guardando. Ver Services/Huella.cs.
        var choques = 0;
        var ajenos  = 0;

        var enBase = Db.TravCostos.Where(c => c.TravesiaId == id).ToList();
        for (var i = 0; i < n; i++)
        {
            var c = enBase.FirstOrDefault(x => x.Id == fid[i]);
            var esNueva = c == null;
            if (c == null) { c = new TravCosto { TravesiaId = id }; }

            // Una fila nueva no tiene con qué compararse: entra entera.
            var h = esNueva
                  ? Huella.Separar(null, Huella.CamposCosto)
                  : Huella.Separar(orig.ElementAtOrDefault(i), Huella.CamposCosto);
            var toco = esNueva;

            bool Tomar(string enviado, string hue, string act)
            {
                if (esNueva) return true;
                if (!Huella.Cambio(enviado, hue))
                {
                    if (Huella.Cambio(act, hue)) ajenos++;
                    return false;
                }
                if (Huella.Cambio(act, hue)) choques++;
                toco = true;
                return true;
            }

            var nomEnv = (nombre[i] ?? "").Trim();
            if (Tomar(Huella.T(nomEnv), h[0], Huella.T(c.Nombre))) c.Nombre = nomEnv;

            var gruEnv = string.IsNullOrWhiteSpace(grupo.ElementAtOrDefault(i)) ? "Gastos" : grupo[i];
            if (Tomar(Huella.T(gruEnv), h[1], Huella.T(c.Grupo))) c.Grupo = gruEnv;

            var basEnv = BaseCosto.Valida(bas.ElementAtOrDefault(i));
            if (Tomar(Huella.T(basEnv), h[2], Huella.T(c.Base))) c.Base = basEnv;

            if (Tomar(Huella.N(precio[i]), h[3], Huella.N(c.Precio))) c.Precio = precio[i];

            if (Tomar(Huella.N(Math.Max(0, cuantos[i])), h[4], Huella.N(c.Cuantos)))
                c.Cuantos = Math.Max(0, cuantos[i]);

            if (Tomar(Huella.N(Math.Max(1, dias[i])), h[5], Huella.N(c.Dias)))
                c.Dias = Math.Max(1, dias[i]);

            var libEnv = c.Base == BaseCosto.Guia
                       ? Math.Max(0, liberados.ElementAtOrDefault(i)) : 0;
            if (Tomar(Huella.N(libEnv), h[6], Huella.N(c.Liberados))) c.Liberados = libEnv;

            var notEnv = Limpio(nota.ElementAtOrDefault(i));
            if (Tomar(Huella.T(notEnv), h[7], Huella.T(c.Nota))) c.Nota = notEnv;

            // El orden en que se ven las filas no es de nadie: lo deja el último.
            c.Orden = i + 1;

            if (string.IsNullOrWhiteSpace(c.Nombre)) { if (!esNueva) Db.TravCostos.Remove(c); continue; }
            // La firma va sólo en las filas que de verdad cambiaron.
            if (toco) Firmar(c);
            if (esNueva) Db.TravCostos.Add(c);
        }
        Db.SaveChanges();

        // EL MOLDE SE VUELCA SOLO A TODAS LAS SALIDAS. El costo de una travesía es
        // uno solo para todas las fechas: lo que se guarda acá es lo que vale en
        // las nueve salidas. No hay que apretar ningún botón de más.
        var (salidas, precios, nuevas, sacadas) = VolcarATodas(id);
        Aviso = salidas == 0
            ? "Costos guardados. Todas las salidas de esta travesía ya decían lo mismo."
            : $"Costos guardados y volcados a {salidas} salida(s): {precios} precio(s), "
              + $"{nuevas} fila(s) agregada(s) y {sacadas} sacada(s). "
              + "Lo único que quedó como estaba son las filas que ya tienen plata paga.";

        // Si mientras tanto guardó otra persona, se dice acá mismo.
        if (ajenos > 0)
            Aviso += $" Mientras tanto otra persona cambió {ajenos} dato(s): quedaron como los dejó.";
        if (choques > 0)
            Aviso += $" OJO: en {choques} dato(s) los dos escribieron encima al mismo tiempo y quedó lo tuyo.";

        // Si quedaron dos filas con el mismo nombre, se avisa acá mismo.
        var repetidos = Db.TravCostos.Where(c => c.TravesiaId == id).ToList()
            .Where(c => !string.IsNullOrWhiteSpace(c.Nombre))
            .GroupBy(c => c.Nombre.Trim().ToLowerInvariant())
            .Where(gr => gr.Count() > 1)
            .Select(gr => "«" + gr.First().Nombre.Trim() + "»")
            .ToList();
        if (repetidos.Count > 0)
            Aviso += " OJO: hay " + (repetidos.Count == 1 ? "una fila repetida" : "filas repetidas")
                   + " con el mismo nombre (" + string.Join(", ", repetidos)
                   + "). Ponele adelante el día al que corresponde cada una.";
        return RedirectToPage(new { id });
    }

    // Saca una fila del molde de la travesia (el tachito).
    //
    // Toca SOLO la plantilla: las salidas que ya tienen el operativo abierto se
    // quedan con lo que tienen cargado, que es lo que de verdad se pago.
    public IActionResult OnPostBorrarFila(int tid, int fila)
    {
        if (!PuedeEditar) return RedirectToPage(new { id = tid });
        var c = Db.TravCostos.FirstOrDefault(x => x.Id == fila && x.TravesiaId == tid);
        if (c == null) { Aviso = "Esa fila ya no está."; return RedirectToPage(new { id = tid }); }

        var nombre = c.Nombre;
        Db.TravCostos.Remove(c);
        Db.SaveChanges();

        // Si se saca del molde, se saca de todas las salidas: el costo es uno solo.
        // Donde ya se pagó algo, la fila queda — eso es plata que salió de verdad.
        var (salidas, _, _, sacadas) = VolcarATodas(tid);
        Aviso = $"Se borró «{nombre}» del molde"
              + (sacadas > 0 ? $" y de {salidas} salida(s)." : ".")
              + " Donde esa fila ya tenía plata paga quedó como estaba.";
        return RedirectToPage(new { id = tid });
    }

    // PASA LOS COSTOS A LAS SALIDAS YA ABIERTAS: los que se agregaron, los que
    // se renombraron y tambien EL PRECIO. Antes el precio no se pasaba y el
    // operativo podia decir $ 0 donde los costos decian 20.000.
    //
    // Lo unico que no se toca nunca es una fila que ya tiene plata, tilde, nota
    // o comprobante: eso es lo que de verdad se pago y no lo pisa nadie.
    public IActionResult OnPostPasar(int id)
    {
        if (!PuedeEditar) return RedirectToPage(new { id });

        var (salidas, precios, nuevas, sacadas) = VolcarATodas(id);
        Aviso = salidas == 0
            ? "Todas las salidas ya decían lo mismo que estos costos."
            : $"Listo en {salidas} salida(s): {precios} precio(s) corregido(s), "
              + $"{nuevas} fila(s) agregada(s) y {sacadas} sacada(s). "
              + "Las filas que ya tienen plata paga quedaron como estaban.";
        return RedirectToPage(new { id });
    }

    public IActionResult OnPostDatos(int id, string nombre, string? detalle,
                                     int dias, decimal precio, int cupos, int minimo, int guias,
                                     string? lugares)
    {
        if (!PuedeEditar) return RedirectToPage(new { id });
        var t = Db.TravTravesias.FirstOrDefault(x => x.Id == id);
        if (t != null)
        {
            t.Nombre  = (nombre ?? "").Trim();
            t.Detalle = Limpio(detalle);
            t.Dias    = Math.Max(1, dias);
            t.Lugares = Limpio(lugares);
            t.Precio  = precio;
            t.Cupos   = Math.Max(1, cupos);
            t.Minimo  = Math.Max(1, minimo);
            t.Guias   = Math.Max(0, guias);
            Db.SaveChanges();
            Aviso = "Datos de la travesía guardados.";
        }
        return RedirectToPage(new { id });
    }

    // Copia la estructura de otra travesía (sin precios) para no empezar en blanco
    public IActionResult OnPostCopiar(int id, int desde)
    {
        if (!PuedeEditar) return RedirectToPage(new { id });
        if (Db.TravCostos.Any(c => c.TravesiaId == id))
        {
            Aviso = "Esa travesía ya tiene costos: no se copió nada.";
            return RedirectToPage(new { id });
        }
        var orig = Db.TravCostos.Where(c => c.TravesiaId == desde).OrderBy(c => c.Orden).ToList();
        foreach (var c in orig)
            Db.TravCostos.Add(new TravCosto
            {
                TravesiaId = id, Nombre = c.Nombre, Grupo = c.Grupo, Base = c.Base,
                Precio = 0m, Cuantos = c.Cuantos, Dias = c.Dias, Orden = c.Orden
            });
        Db.SaveChanges();
        Aviso = $"Se copió la estructura ({orig.Count} filas), toda en cero. Ahora cargá los precios.";
        return RedirectToPage(new { id });
    }

    private static string? Limpio(string? s)
        => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
