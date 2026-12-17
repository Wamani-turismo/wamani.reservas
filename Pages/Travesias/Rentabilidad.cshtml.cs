using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Pages.Travesias;

// CUANTO RINDE CADA TRAVESIA.
//
// Se elige una de las tres y se le va sumando gente: el costo, la ganancia y lo
// que le toca a cada uno se mueven al instante, sin recargar. Es la misma idea
// que la Rentabilidad de las excursiones de Wamani.
//
// Aca NO se compara lo teorico con lo cargado: eso es de una salida concreta y
// se mira en "Teorica vs real". Esto es el molde, antes de que salga nadie.
public class RentabilidadModel : TravBase
{
    public RentabilidadModel(AppDbContext db) : base(db) { }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }

    public TravTravesia Actual { get; set; } = new();
    public List<TravCosto> Filas { get; set; } = new();

    public void OnGet()
    {
        CargarTodo();
        if (Travesias.Count == 0) return;
        if (Id <= 0 || !Travesias.Any(t => t.Id == Id)) Id = Travesias[0].Id;
        Actual = Trav(Id);
        Filas = Costos.Where(c => c.TravesiaId == Id)
                      .OrderBy(c => GrupoDia.Rango(c.Grupo))
                      .ThenBy(c => c.Orden).ThenBy(c => c.Id).ToList();
    }

    // Como lo lee el javascript: pax / guia / fijo.
    public static string Modo(TravCosto c) => c.Base switch
    {
        BaseCosto.Pax  => "pax",
        BaseCosto.Guia => "guia",
        _              => "fijo",
    };

    public int Minimo => Math.Max(1, Actual.Minimo);
    public int Cupos  => Math.Max(Minimo, Actual.Cupos);
}
