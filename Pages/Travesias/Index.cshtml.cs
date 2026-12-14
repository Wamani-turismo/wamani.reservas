using Wamani.Reservas.Data;

namespace Wamani.Reservas.Pages.Travesias;

// EL RESUMEN. Lo primero que ven los dos al entrar: cuánto tiene cada uno,
// quién le debe a quién y cómo viene cada salida.
public class IndexModel : TravBase
{
    public IndexModel(AppDbContext db) : base(db) { }
    public void OnGet() => CargarTodo();
}
