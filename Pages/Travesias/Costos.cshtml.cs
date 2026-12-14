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
    public int Guias { get; set; } = 2;

    public void OnGet()
    {
        CargarTodo();
        if (Travesias.Count == 0) return;
        if (Id <= 0 || !Travesias.Any(t => t.Id == Id)) Id = Travesias[0].Id;
        Actual = Trav(Id);
        Filas = Costos.Where(c => c.TravesiaId == Id).OrderBy(c => c.Orden).ThenBy(c => c.Id).ToList();
        var fg = Filas.FirstOrDefault(c => c.EsGuia);
        Guias = fg != null ? Math.Max(0, fg.Cuantos) : 2;
        if (Simular <= 0) Simular = Math.Max(1, Actual.Minimo);
    }

    public decimal TotalFila(TravCosto c) => TravCalc.Total(c, Simular, Guias);
    public int CantFila(TravCosto c) => TravCalc.Cantidad(c, Simular, Guias);
    public decimal CostoTotal => Filas.Sum(TotalFila);
    public decimal Vendido => Simular * Actual.Precio;
    public decimal Ganancia => Vendido - CostoTotal;

    // Con cuánta gente la travesía deja de perder plata
    public int ParaEmpatar()
    {
        if (Actual.Precio <= 0) return 0;
        for (var n = 1; n <= 60; n++)
            if (n * Actual.Precio - Filas.Sum(c => TravCalc.Total(c, n, Guias)) >= 0) return n;
        return 0;
    }

    public IActionResult OnPostGuardar(int id, List<int> fid, List<string> nombre,
        List<string> grupo, List<string> bas, List<decimal> precio, List<int> cuantos,
        List<int> dias, List<string> liberable, List<string> esGuia,
        List<string?> nota, List<string?> aConfirmar)
    {
        if (!PuedeEditar) return RedirectToPage(new { id });

        // Las listas vienen emparejadas por posición: una fila aporta un valor a
        // cada una. Si no coinciden, no se guarda nada antes que guardar mal.
        var n = fid.Count;
        if (nombre.Count != n || precio.Count != n || cuantos.Count != n || dias.Count != n)
        {
            Aviso = "No se guardó: el formulario llegó incompleto.";
            return RedirectToPage(new { id });
        }

        var enBase = Db.TravCostos.Where(c => c.TravesiaId == id).ToList();
        for (var i = 0; i < n; i++)
        {
            var c = enBase.FirstOrDefault(x => x.Id == fid[i]);
            var esNueva = c == null;
            if (c == null) { c = new TravCosto { TravesiaId = id }; }

            c.Nombre     = (nombre[i] ?? "").Trim();
            c.Grupo      = string.IsNullOrWhiteSpace(grupo.ElementAtOrDefault(i)) ? "Gastos" : grupo[i];
            c.Base       = BaseCosto.Valida(bas.ElementAtOrDefault(i));
            c.Precio     = precio[i];
            c.Cuantos    = Math.Max(0, cuantos[i]);
            c.Dias       = Math.Max(1, dias[i]);
            c.Liberable  = Marcado(liberable, i);
            c.EsGuia     = Marcado(esGuia, i);
            c.Nota       = Limpio(nota.ElementAtOrDefault(i));
            c.AConfirmar = Limpio(aConfirmar.ElementAtOrDefault(i));
            c.Orden      = i + 1;

            if (string.IsNullOrWhiteSpace(c.Nombre)) { if (!esNueva) Db.TravCostos.Remove(c); continue; }
            if (esNueva) Db.TravCostos.Add(c);
        }
        Db.SaveChanges();
        Aviso = "Costos guardados. Las salidas que ya tienen el operativo abierto no se tocaron.";
        return RedirectToPage(new { id });
    }

    public IActionResult OnPostDatos(int id, string nombre, string? detalle,
                                     int dias, decimal precio, int cupos, int minimo)
    {
        if (!PuedeEditar) return RedirectToPage(new { id });
        var t = Db.TravTravesias.FirstOrDefault(x => x.Id == id);
        if (t != null)
        {
            t.Nombre  = (nombre ?? "").Trim();
            t.Detalle = Limpio(detalle);
            t.Dias    = Math.Max(1, dias);
            t.Precio  = precio;
            t.Cupos   = Math.Max(1, cupos);
            t.Minimo  = Math.Max(1, minimo);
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
                Precio = 0m, Cuantos = c.Cuantos, Dias = c.Dias,
                Liberable = c.Liberable, EsGuia = c.EsGuia,
                AConfirmar = "falta el precio", Orden = c.Orden
            });
        Db.SaveChanges();
        Aviso = $"Se copió la estructura ({orig.Count} filas), toda en cero. Ahora cargá los precios.";
        return RedirectToPage(new { id });
    }

    private static bool Marcado(List<string> lista, int i)
    {
        var v = lista.ElementAtOrDefault(i);
        return v == "1" || v == "true" || v == "on";
    }

    private static string? Limpio(string? s)
        => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
