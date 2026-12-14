using System;
using System.Collections.Generic;
using System.Linq;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Services;

// Un grupo de interesados que podrían viajar juntos: misma región y un rango de
// fechas que le sirve a todos. Es lo que hace saltar la campanita.
public class GrupoUnion
{
    public string Region { get; set; } = "";

    // La ventana que le sirve a TODOS los del grupo (la parte en que se pisan).
    public DateTime Desde { get; set; }
    public DateTime Hasta { get; set; }

    public List<Interesado> Gente { get; set; } = new();

    public int Personas => Gente.Count;

    public string Clave => Region + "|" + string.Join(",", Gente.Select(g => g.Id).OrderBy(x => x));

    public string Fechas =>
        Desde.Date == Hasta.Date
            ? Desde.ToString("dd/MM/yy")
            : $"{Desde:dd/MM/yy} → {Hasta:dd/MM/yy}";
}

public static class Uniones
{
    // Busca grupos de 2 o más interesados de la misma región cuyas fechas se pisan.
    // Los que ya se les pasó la fecha (FechaHasta anterior a hoy) no se cuentan.
    public static List<GrupoUnion> PorRegion(IEnumerable<Interesado> interesados, DateTime hoy)
    {
        var grupos = new List<GrupoUnion>();

        var porRegion = interesados
            .Where(i => !string.IsNullOrWhiteSpace(i.Region) && i.FechaHasta.Date >= hoy.Date)
            .GroupBy(i => i.Region.Trim(), StringComparer.OrdinalIgnoreCase);

        foreach (var region in porRegion)
        {
            var gente = region.OrderBy(i => i.FechaDesde).ThenBy(i => i.Id).ToList();
            if (gente.Count < 2) continue;

            // Se prueba a cada uno como "ancla" y se le suman los que entran en la
            // ventana común. Así no se escapa ninguna coincidencia posible.
            foreach (var ancla in gente)
            {
                var grupo = new GrupoUnion
                {
                    Region = region.Key,
                    Desde = ancla.FechaDesde.Date,
                    Hasta = ancla.FechaHasta.Date
                };
                grupo.Gente.Add(ancla);

                foreach (var otro in gente)
                {
                    if (otro.Id == ancla.Id) continue;
                    if (otro.FechaDesde.Date > grupo.Hasta || otro.FechaHasta.Date < grupo.Desde) continue;

                    grupo.Gente.Add(otro);
                    if (otro.FechaDesde.Date > grupo.Desde) grupo.Desde = otro.FechaDesde.Date;
                    if (otro.FechaHasta.Date < grupo.Hasta) grupo.Hasta = otro.FechaHasta.Date;
                }

                if (grupo.Personas >= 2) grupos.Add(grupo);
            }
        }

        // Sacar los repetidos y los que son un pedazo de otro grupo más grande
        var unicos = grupos
            .GroupBy(g => g.Clave)
            .Select(g => g.First())
            .ToList();

        var finales = unicos
            .Where(g => !unicos.Any(otro =>
                otro.Clave != g.Clave
                && otro.Personas > g.Personas
                && g.Gente.All(p => otro.Gente.Any(q => q.Id == p.Id))))
            .OrderBy(g => g.Desde)
            .ThenBy(g => g.Region)
            .ToList();

        return finales;
    }
}
