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

// Una salida YA CARGADA (excursión + fecha, con gente adentro) a la que se le puede
// sumar alguien de Interesados que quiere esa misma región en esas fechas.
public class SalidaParaSumar
{
    public int ExcursionId { get; set; }
    public string Excursion { get; set; } = "";
    public string Region { get; set; } = "";

    public DateTime FechaDesde { get; set; }
    public DateTime FechaHasta { get; set; }

    // Los que ya están anotados en esa salida
    public int Pasajeros { get; set; }
    public int Minimo { get; set; }
    public int Faltan => Math.Max(0, Minimo - Pasajeros);
    public bool Sale => Faltan == 0;

    // Los interesados que podrían sumarse
    public List<Interesado> Candidatos { get; set; } = new();

    public string Fechas =>
        FechaDesde.Date == FechaHasta.Date
            ? FechaDesde.ToString("dd/MM/yy")
            : $"{FechaDesde:dd/MM/yy} → {FechaHasta:dd/MM/yy}";
}

public static class Uniones
{
    // Salidas ya cargadas a las que se les puede sumar un interesado: la excursión es de
    // la región que esa persona pidió y las fechas de la salida caen dentro del rango en
    // que puede viajar. Las excursiones sin región cargada no se cruzan con nadie.
    public static List<SalidaParaSumar> ConSalidas(
        IEnumerable<Interesado> interesados,
        IEnumerable<Reserva> reservas,
        IEnumerable<Excursion> excursiones,
        DateTime hoy)
    {
        var porExcursion = excursiones
            .GroupBy(e => e.Id)
            .ToDictionary(g => g.Key, g => g.First());

        var gente = interesados
            .Where(i => !string.IsNullOrWhiteSpace(i.Region) && i.FechaHasta.Date >= hoy.Date)
            .ToList();
        if (gente.Count == 0) return new List<SalidaParaSumar>();

        var salidas = new List<SalidaParaSumar>();

        // Una "salida" es excursión + día de inicio, igual que en Reservas y Operativo
        var grupos = reservas
            .Where(r => r.ExcursionId is not null && r.FechaDesde.Date >= hoy.Date)
            .GroupBy(r => new { Id = r.ExcursionId!.Value, F = r.FechaDesde.Date });

        foreach (var g in grupos)
        {
            if (!porExcursion.TryGetValue(g.Key.Id, out var exc)) continue;
            if (string.IsNullOrWhiteSpace(exc.Region)) continue;

            var pasajeros = g.Sum(r => r.CantidadPersonas);
            // Si ya está llena no tiene sentido avisar
            if (exc.MaximoPersonas > 0 && pasajeros >= exc.MaximoPersonas) continue;

            var desde = g.Key.F;
            var hasta = g.Max(r => r.FechaHasta.Date);

            var candidatos = gente
                .Where(i => string.Equals(i.Region, exc.Region, StringComparison.OrdinalIgnoreCase)
                            && i.FechaDesde.Date <= hasta
                            && i.FechaHasta.Date >= desde)
                .OrderBy(i => i.Nombre)
                .ToList();

            if (candidatos.Count == 0) continue;

            salidas.Add(new SalidaParaSumar
            {
                ExcursionId = g.Key.Id,
                Excursion = string.IsNullOrWhiteSpace(exc.Nombre)
                    ? g.Select(r => r.Excursion).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? ""
                    : exc.Nombre,
                Region = exc.Region,
                FechaDesde = desde,
                FechaHasta = hasta,
                Pasajeros = pasajeros,
                Minimo = g.Max(r => r.MinimoPersonas),
                Candidatos = candidatos
            });
        }

        return salidas.OrderBy(s => s.FechaDesde).ToList();
    }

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
