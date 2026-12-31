# Auditoría del módulo 🏔 Travesías con Canuto

**Fecha:** 29 de diciembre de 2026
**Qué se revisó:** las nueve pantallas de Travesías, las cuentas de plata y el aislamiento contra la caja de Wamani.
**Cómo:** se levantó el sistema entero en la compu (SQLite), se entró con usuario y contraseña y se manejaron las pantallas por HTTP como lo haría una persona: se cargaron 56 salidas de prueba, 90 reservas, cobros, pagos, cierres y liquidaciones. Cada número que figura acá se comparó contra la cuenta hecha a mano aparte. **No se tocó nada de producción (Render/PostgreSQL) y no se cambió ni una línea de código.**

---

## EL VEREDICTO

**Sí, se pueden empezar a cargar reservas reales mañana.** Las cuentas del módulo están bien: el costo por pasajero, el salto del segundo guía en 7 personas, el reparto al 50 %, el congelamiento y el aislamiento contra la caja de Wamani dieron exactos al peso en las 27 simulaciones que se corrieron.

**Pero hay tres cosas que hay que evitar hasta que se arreglen:**

1. **No apretar «Rehacer desde la plantilla»** si en los Costos hay dos filas que se llaman igual: borra una y la plata desaparece de la cuenta (ver Falla C).
2. **No poner los guías en cero** en el operativo: al guardar se borran todos los «guías liberados» de esa salida y no vuelven (Falla B).
3. **Al cargar un cobro, mirar dos veces el monto.** Si se cobra de más (un cero de más), el sistema no avisa nada y le promete esa mitad de más a Canuto (Falla D).

Y dos números que se leen mal pero no rompen nada: la lista de movimientos de la Caja no cierra contra el total de arriba cuando hay rendiciones ya pagadas (Falla A), y el «Para empatar» de Rentabilidad cambia según dónde quedó el deslizador (Falla E).

---

## Antes que nada: una aclaración sobre los números

La base de datos de prueba que arma el sistema en la compu es **una foto vieja**: trae Iruya a $1.100.000, Tilcara casi sin precios y Alto Calilegua vacía. Los valores verificados del 29/12 (los de la tabla de abajo) **sólo están en producción**.

Para poder auditar contra esos valores se cargaron los costos a mano, por la pantalla de Costos, hasta que las nueve cifras base dieran exactamente las verificadas. Que el control global cerrara solo en **$21.721.000** confirma que los valores cargados son los correctos.

Lo que esto significa: **se auditó que las cuentas del sistema estén bien**, y eso está probado. Lo que no se pudo auditar es si las filas de costo que hoy hay cargadas en producción son las que Lautaro quiere; eso se mira entrando a la pantalla de Costos de cada travesía.

---

## 1. Las cuentas base — **CUMPLE**

Sacado de la pantalla de Costos, con la cuenta `cantidad × precio × días` fila por fila:

| Travesía | Por pasajero | Por guía | Fijo del grupo |
|---|---|---|---|
| Iruya – Nazareno | $ 281.500 | $ 781.500 | $ 1.500.000 |
| Tilcara – Calilegua | $ 352.000 | $ 815.000 | $ 1.950.000 |
| Alto Calilegua | $ 377.000 | $ 700.000 | $ 1.450.000 |

Las nueve cifras dieron **idénticas** a las verificadas.

**El control global:** con cero pasajeros anotados, el Resumen dice que falta pagar **$ 21.721.000**.

A mano: 4 salidas de Iruya × ($1.500.000 + $781.500) + 3 de Tilcara × ($1.950.000 + $815.000) + 2 de Alto × ($1.450.000 + $700.000) = $9.126.000 + $8.295.000 + $4.300.000 = **$21.721.000**. **Cierra al peso.**

---

## 2. Salidas con distinta cantidad de gente — **CUMPLE**

Se crearon 27 salidas nuevas (3 travesías × 9 cantidades) y se cargaron reservas de verdad con **varios titulares por salida** (por ejemplo, 7 personas = tres grupos de 3, 2 y 2). Fórmula de control: `pax × costoPorPasajero + guías × costoPorGuía + fijoDelGrupo`.

| Pasajeros | Guías | Iruya (sistema = a mano) | Tilcara | Alto |
|---|---|---|---|---|
| 1 | 1 | $ 2.563.000 | $ 3.117.000 | $ 2.527.000 |
| 2 | 1 | $ 2.844.500 | $ 3.469.000 | $ 2.904.000 |
| 4 | 1 | $ 3.407.500 | $ 4.173.000 | $ 3.658.000 |
| 6 | 1 | $ 3.970.500 | $ 4.877.000 | $ 4.412.000 |
| **7** | **2** | **$ 5.033.500** | **$ 6.044.000** | **$ 5.489.000** |
| 8 | 2 | $ 5.315.000 | $ 6.396.000 | $ 5.866.000 |
| 12 | 2 | $ 6.441.000 | $ 7.804.000 | $ 7.374.000 |
| 20 | 4 | $ 10.256.000 | $ 12.250.000 | $ 11.790.000 |
| 21 | 4 | $ 10.537.500 | $ 12.602.000 | $ 12.167.000 |

**27 de 27 exactas**, tanto en «Previsto» como en «Cargado en este operativo», y el «vendido» también (pax × $1.200.000).

**El salto de 7 pasajeros, que es el que más mueve el margen.** En Iruya: con 6 personas el costo es $3.970.500 y con 7 es $5.033.500. La diferencia es $1.063.000 = una persona más ($281.500) **más un guía entero** ($781.500). Está bien contado: entran el sueldo del segundo guía, sus comidas y sus noches, todo junto. La ganancia pasa de $3.229.500 (6 personas) a $3.366.500 (7): con una persona más se gana sólo $137.000 más. El sistema lo refleja correctamente, y la pantalla hasta avisa: *«Si quedan 7 u 8 personas, antes que sumar un guía conviene pagarle un poco más al arriero»*.

**El reparto al 50 %** se verificó con plata de verdad cargada. Ejemplo de Alto Calilegua con 7 personas: cobró Wamani $3.200.000 y Canuto $900.000 (total $4.100.000); pagó Wamani $1.650.000. Ganancia $2.450.000, a cada uno $1.225.000. Wamani tiene en la mano $1.550.000, así que **le pasa $325.000 a Canuto**. Comprobación: Wamani queda con $1.225.000 y Canuto con $900.000 + $325.000 = $1.225.000. **Exacto.**

**21 pasajeros con cupo de 20:** el sistema **lo acepta sin bloquear y sin avisar**. Cobra bien las 21 personas y pone 4 guías; la plata está bien contada. Lo único que se puede criticar es que muestre *«21 de 20 cupos (0 libres)»* en vez de marcar en rojo que se pasó por uno. ¿Es razonable? **Sí, para una agencia chica**: a veces entra uno más y se arregla. Pero conviene que avise, porque hoy nada distingue 20 de 21 a simple vista.

---

## 3. Cuántos guías van — **CUMPLE**

La regla es uno cada seis. Verificada en todos los cortes, cargando gente de verdad:

| Pasajeros | 5 | 6 | 7 | 11 | 12 | 13 | 18 | 19 |
|---|---|---|---|---|---|---|---|---|
| La regla dice | 1 | 1 | 2 | 2 | 2 | 3 | 3 | 4 |
| El sistema pone | 1 | 1 | 2 | 2 | 2 | 3 | 3 | 4 |

Los ocho cortes correctos, y el costo de cada uno también (por ejemplo 13 personas en Iruya: $7.504.000 = 13 × $281.500 + 3 × $781.500 + $1.500.000).

**La cajita de guías a mano pisa la regla.** En una salida de Iruya con 7 personas (la regla pone 2 guías, costo $5.033.500):

- Puesto a mano en **1 guía**: $4.252.000. **Bajó exactamente $781.500**, que es un guía entero. Se fueron de la cuenta su sueldo, sus comidas y sus noches: **todo lo del segundo guía desapareció**, no una parte.
- Puesto a mano en **3 guías**: $5.815.000 (= +$781.500).
- Destildado: vuelve solo a $5.033.500.

---

## 4. Guías liberados — **CUMPLE**

En una salida de Iruya con 7 personas y 2 guías, partiendo de $5.033.500:

| Liberados en la cena ($20.000) | Liberados en el hospedaje ($30.000) | Sistema | A mano |
|---|---|---|---|
| 1 | 0 | $ 5.013.500 | $ 5.013.500 |
| 2 | 0 | $ 4.993.500 | $ 4.993.500 |
| 0 | 1 | $ 5.003.500 | $ 5.003.500 |
| 0 | 2 | $ 4.973.500 | $ 4.973.500 |
| 2 | 2 | $ 4.933.500 | $ 4.933.500 |

**Cada liberado resta exactamente una unidad de esa fila y nada más.** Se probó en una comida y en un hospedaje, con 1 y con 2.

**Liberar sólo sirve en las filas «por guía».** Se mandó «liberar 2» en una fila *por pasajero*: el costo no se movió ($5.033.500) y en la base quedó guardado `Liberados = 0`. No tiene efecto, ni siquiera se guarda.

---

## 5. El congelamiento de los costos — **CUMPLE**

Esta es la parte más delicada y los dos comportamientos conviven bien. Contado en orden:

**a) Mirar no escribe.** Se contaron las filas de todas las tablas, se abrieron las nueve pantallas del módulo y los nueve operativos, y se volvió a contar: **idéntico** (0 filas de gasto antes, 0 después). El «falta pagar» de la empresa siguió en $21.721.000. Mientras la salida está abierta y vacía, las filas se dibujan desde la plantilla **en memoria**, y abrir la pantalla no escribe un solo renglón.

**b) Se congela con la primera reserva.** Una salida nueva de Iruya tenía 0 filas guardadas. Al anotar el primer grupo pasó a tener **29 filas** en la base, que son las 29 del molde. A partir de ahí la plata de esa salida es suya.

**c) Guardar los Costos vuelca el molde a todas las salidas abiertas.** Se cambió un precio y llegó a **las 11 salidas abiertas de Iruya** (las que tienen filas guardadas). Las 4 que todavía no tienen ni una fila no hace falta tocarlas: siguen el molde solas.

**La prueba completa que se pidió.** En una salida de Iruya con 7 personas (dos grupos):

| Fila | Precio antes | En el molde se puso | Precio después | Esperado |
|---|---|---|---|---|
| Hospedaje Chiyayoc — **con seña de $50.000** | $ 30.000 | $ 99.000 | **$ 30.000** | intacta ✔ |
| Hospedaje Rodeo Colorado — **sin plata** | $ 70.000 | $ 88.000 | **$ 88.000** | actualizada ✔ |

La que tenía plata encima **quedó intacta** y la otra **se actualizó**. Lo mismo pasa con una fila que tiene un comprobante subido: se le cargó una imagen a una fila, después se puso el molde en $777.000 y la fila se quedó en $91.000. Un comprobante protege igual que la plata.

**Las salidas cerradas tampoco se tocan.** Se cerró una salida de Alto Calilegua, después se subió el precio de la traffic de $1.000.000 a $3.000.000 en los Costos, y la fila de esa salida se quedó en $1.000.000.

**Una aclaración importante para Lautaro:** «congelar» **no** quiere decir que una salida con gente anotada quede inmune a los Costos. Quiere decir que quedan inmunes **las filas que ya tienen plata encima**. Si mañana se corrige el precio de un hospedaje en los Costos, ese precio baja a todas las salidas abiertas, tengan gente o no, salvo donde ya se pagó algo. Es lo que el módulo quiere hacer a propósito (el costo de una travesía es uno solo para todas las fechas), pero conviene tenerlo claro.

> **Nota menor, de orden:** hay comentarios viejos en el código que dicen lo contrario («cambiar un precio en la plantilla NO toca las salidas ya abiertas», en `Models/Travesias.cs` sobre `TravGasto` y en `TravBase.AsegurarOperativo`). Hoy no es así. No afecta a ningún número, pero conviene corregir esos comentarios para que dentro de seis meses nadie se confunda.

---

## 6. El arreglo de hoy (`NotaPropia`) — **CUMPLE**

Los tres caminos, verificados uno por uno:

**(a) Cambiar la nota en los Costos baja a todas las salidas abiertas.** Se puso «NOTA NUEVA DEL MOLDE v1» en una fila de Iruya: llegó a **las 11 salidas abiertas**, todas con la nota nueva. *Este es el bug que se arregló hoy y está arreglado.*

**(b) Una nota escrita en UNA salida no la pisa nadie.** Se escribió «ACÁ EL REFUGIO NOS CAMBIÓ EL MENÚ» en una sola salida. Después se cambió el molde a «v2»: esa salida **se quedó con su nota** y las otras diez pasaron a «v2».

**(c) Borrando la nota, la fila vuelve a seguir al molde.** Se borró la nota propia (quedó `NotaPropia = 0`), se cambió el molde a «v3» y la fila **volvió a tomar «v3»**.

**Lo mismo con el botón «Rehacer desde la plantilla»:** una nota que venía del molde se actualizó al rehacer; una nota propia de la salida **sobrevivió** al rehacer; y una fila rehecha tomó la nota nueva del molde. Los tres caminos también andan por ese botón.

---

## 7. Los pagos — **CUMPLE** (con dos reparos)

Se cargaron señas y saldos con sus fechas, el tilde de pagado y comprobantes de verdad (archivos subidos, que quedaron en disco y en la base).

**Falta cobrar.** Salida de Alto Calilegua, 7 personas, vendido $8.400.000. Se cobró: seña $1.200.000 + saldo $2.000.000 por Wamani y seña $900.000 por Canuto = $4.100.000. Falta cobrar a mano: $8.400.000 − $4.100.000 = **$4.300.000**. El sistema: **$4.300.000**.

**Falta pagar.** Del operativo ($5.489.000) se pagó: traffic con seña $400.000 + saldo $600.000 (= $1.000.000, el total); arriero con el tilde de pagado ($30.000 × 5 días = $150.000); sueldo de los guías con seña $500.000 de $1.000.000. Pagado = $1.650.000. Falta pagar a mano: $5.489.000 − $1.650.000 = **$3.839.000**. El sistema: **$3.839.000**.

**La Caja cuadra** (las tarjetas de arriba). Se volvió a calcular toda la plata del módulo desde la base, por separado, y las tarjetas coincidieron al peso: «Tiene Wamani» $1.500.000, «Tiene Canuto» $900.000, «Gastó Wamani» $1.700.000, «Gastó Canuto» $0. (Lo que no cuadra es la *lista de movimientos* de abajo cuando hay rendiciones pagadas: ver **Falla A**.)

**Compromisos muestra lo que tiene que mostrar.** Recalculado a mano contra la base, todo exacto: «En la caja hoy» $2.400.000, «Va a entrar» $307.900.000, «Va a salir» $179.236.000, «Proyección» $131.064.000. Y lo más importante: **las salidas sin una sola persona anotada no entran en la proyección** — su previsto figura aparte, por $21.721.000, que es justo el control global del punto 1. Una salida cerrada y sin liquidar aparece con nombre y apellido: *«Rendición con Canuto · Tilcara – Calilegua · Entra · $460.000 · Canuto paga»*, que es exactamente la rendición congelada de esa salida.

**Teórica vs real explica la diferencia con el detalle correcto.** En una salida de Alto con 7 personas se liberó 1 guía en la cena ($77.000) y se corrigió el almuerzo de $150.000 a $170.000:

| | Teórico | Real | Diferencia | Por qué dice el sistema |
|---|---|---|---|---|
| Cena de bienvenida · guías | $ 154.000 | $ 77.000 | −$ 77.000 | «liberaron 1 guía» |
| Día 3 · Almuerzo en marcha | $ 1.050.000 | $ 1.190.000 | +$ 140.000 | «cambió el precio» |
| **Total** | **$ 5.489.000** | **$ 5.552.000** | **+$ 63.000** | |

A mano: $5.489.000 − $77.000 + 7 × $20.000 = **$5.552.000**. Exacto, y **cada diferencia tiene su explicación en castellano al lado**.

**Importes raros:**

- **Cero:** rechazado, no se guarda nada. ✔
- **Decimales:** se aceptan y se guardan bien ($1.234,56). En pantalla se redondea, que es lo correcto.
- **Negativos:** se aceptan sin aviso (ver **Falla J**). Sirve para registrar una devolución, pero nada lo dice.
- **Seña mayor que el total:** se acepta y **no avisa en ningún lado** (ver **Falla D**). Es el reparo serio de este punto.

---

## 8. Cerrar y liquidar — **CUMPLE**

Son dos momentos distintos y el sistema los distingue bien.

**Cerrar congela la foto.** Se cerró la salida de Alto con 7 personas y quedó guardado: ingresos $4.100.000, gastos $1.650.000, a cada uno $1.225.000, ajuste −$325.000 (Wamani le pasa a Canuto). **Los cuatro números idénticos a la cuenta a mano.**

**Después de cerrar, cambiar un precio no mueve la rendición ya acordada.** Se subió la traffic de $1.000.000 a $3.000.000 en los Costos. La rendición congelada quedó **exactamente igual** en los cuatro campos, y la fila del operativo de esa salida tampoco se movió. La rendición acordada con Canuto está a salvo.

**Recién al cerrar, Rentabilidad suma el 50 %.** El Resumen muestra *«Le toca a cada uno (cerradas) $1.225.000 · pendiente de cierre: $950.617»*, que coincide al peso con el recálculo a mano. Mientras la salida está abierta, su mitad va a «pendiente de cierre» y no a la ganancia firme.

**Liquidar mueve la plata de un bolsillo al otro.** Se liquidó la rendición de −$325.000:

| | Antes | Después |
|---|---|---|
| Tiene Wamani | $ 1.550.000 (de esa salida) | $ 1.225.000 |
| Tiene Canuto | $ 900.000 | $ 1.225.000 |
| **Caja total** | **$ 4.351.235** | **$ 4.351.235** |

**La rendición no movió el total de la caja**, que es exactamente como tiene que ser: es plata que pasa de un bolsillo al otro adentro de la misma caja.

---

## 9. El aislamiento — **CUMPLE**

Es la razón de ser del módulo y está bien resuelto.

**De travesías hacia Wamani.** Se sacó una huella digital de **las 29 tablas que no son `Trav*`**. Después se operó el módulo a fondo: crear una salida, anotar una reserva de 5 personas, cobrar una seña de $1.500.000 por Canuto, editar el operativo con señas y guías liberados, cerrar la salida, liquidar la rendición y cargar un gasto extra de $80.000. Se volvió a sacar la huella:

> **Ninguna de las 29 tablas de Wamani cambió. Ni una.**

Y ninguna pantalla de Wamani (Caja, Financiera, Compromisos, Rentabilidad, Gastos, Extras, Fondo, Operativo, Reservas, Inicio, Historial, Quién cargó) muestra un solo peso de travesías: se buscaron los importes propios del módulo ($21.721.000, $1.225.000, $4.351.235 y otros) en el cuerpo de las doce pantallas y **no aparece ninguno**.

**De Wamani hacia travesías.** Se cargó una reserva común de Wamani (3 personas, con seña de $100.000). Las nueve tablas `Trav*` quedaron **idénticas** y los cuatro números del módulo (caja, ganancia cerrada, falta cobrar, falta pagar) no se movieron ni un peso.

---

## 10. El usuario de Canuto — **CUMPLE** (con un faltante)

Se creó un usuario `canuto` con el tilde «Sólo las travesías con Canuto» y se entró con él.

**Entra sólo a Travesías.** Al iniciar sesión va derecho a `/Travesias`. Las diez pantallas del módulo le abren bien (Resumen, Fechas, Costos, Reservas, Operativo, Teórica, Rentabilidad, Compromisos, Caja y Extras).

**Es rebotado de todo lo demás.** Se probaron 22 secciones del panel: Caja, Financiera, Compromisos, Rentabilidad, Gastos, Extras, Fondo, Operativo, Reservas, Cargar reserva, Inicio, Usuarios, Excursiones, Proveedores, Historial, Quién cargó, Objetivos, La Combi, Alias, Consultas, Interesados y Salidas. **Las 22 lo mandan de vuelta a `/Travesias`.** Lo único que ve fuera del módulo es la página pública de la web (la misma que ve cualquiera, sin un solo número de plata).

Y no es sólo la pantalla: se intentó **guardar** una reserva de Wamani directamente desde su sesión y fue rebotado sin escribir nada. El candado también frena los guardados, no sólo las miradas.

**Puede cargar y editar como uno más.** Con su usuario se creó una salida nueva, se anotó una reserva de 4 personas, se cobró una seña de $600.000, se editó el operativo (precio, seña y un guía liberado) y se corrigió un precio en los Costos de la travesía. **Todo le funcionó.**

**Y cada fila queda firmada con su nombre.** Las filas que tocó quedaron con `Canuto Trekking` y la fecha y hora: 1 reserva, 14 filas de operativo y 14 filas de costos. En pantalla se lee «✎ Canuto Trekking · 29/12». Las filas que tocó el admin dicen `Admin`. Se distingue perfectamente quién cargó qué.

> **El faltante (ver Falla H):** los **cobros** (`TravPagos`) **no tienen firma**. Es la única tabla del módulo sin `QuienToco`/`TocadoEl`, y justo es la de la plata que entra. Si mañana aparece un cobro de $900.000 cargado a la cuenta equivocada, no hay forma de saber quién lo escribió.

---

## 11. Casos de borde

**Borrar una reserva que ya tenía pagos — CUMPLE.** Una reserva de 3 personas con $900.000 de seña y $500.000 de saldo. Al borrarla se fueron también sus 2 cobros y sus 3 pasajeros, **no quedó ni un pago huérfano** en toda la base, y los $1.400.000 salieron correctamente de la caja. El operativo quedó con sus 29 filas y la salida volvió a contarse con 0 pasajeros ($2.281.500 = 1 guía + el fijo), que es lo correcto. **Y avisa antes:** el botón pregunta *«¿Borrar la reserva de Fulano, sus pasajeros y sus cobros? No se puede deshacer.»*

**Cambiar la fecha de una reserva — FALLA G** (ver abajo). No se puede.

**Dos reservas en la misma salida — CUMPLE.** Se usó en las 27 simulaciones del punto 2, con hasta cuatro titulares por salida (6+6+5+4 = 21). Los pasajeros se suman bien, los guías salen de la suma y no de cada reserva, y cada grupo cobra por separado.

**Una salida sin costos cargados — CUMPLE.** Se armó una travesía sin ninguna fila de costo y una salida sobre ella. **Ninguna pantalla se rompe** (se abrieron las siete). Muestra costo $0 y avisa en el operativo *«Esta travesía todavía no tiene costos cargados. Cargalos acá»*, y en el Resumen la travesía aparece con *«⚠ todavía no tiene costos cargados»*. Después se anotaron 5 personas: la salida vendió $6.000.000, el costo siguió en $0 (porque no hay nada cargado) y **el aviso sigue a la vista en las dos pantallas**. Está bien resuelto: no miente en silencio.

**El comprobante de reserva en PDF — CUMPLE.** Se bajó el PDF de una reserva con pagos. Sale un PDF de verdad (152 KB, `%PDF-1.7`) y los datos están bien:

> COMPROBANTE de reserva · **Alto Calilegua** · 10/06/2029 al 14/06/2029 · A nombre de **Familia Vilte · 4 persona(s)** · Total **$ 4.800.000** · Abonado **$ 3.200.000** · Resta abonar **$ 1.600.000** · «Seña $ 1.200.000 + saldo $ 2.000.000» · «El saldo se puede abonar hasta 7 días antes del inicio (por ser una travesía de varios días), es decir hasta el 03/06/2029 inclusive.»

El total ($4 × $1.200.000), lo abonado, el resto, las fechas de ida y vuelta (5 días desde el 10/06) y la regla de los 7 días: todo correcto. Los pasajeros sin nombre salen como «(sin nombre)», que es lo que corresponde para que se vea qué falta. Pedir el PDF de una reserva que no existe no rompe nada: vuelve a la pantalla de reservas.

**Listas paralelas desalineadas — CUMPLE hoy, pero el candado está incompleto (FALLA F).**

Primero la buena noticia: **se revisaron todos los formularios en vivo** —los de Costos de las cuatro travesías y los de los 56 operativos— y **todas las listas están alineadas, sin una sola excepción**. Cada fila aporta un valor a cada lista, porque donde un campo no corresponde hay un campo oculto que manda valor igual (por ejemplo, en una fila «por pasajero» el campo «cuántos» viaja oculto). Está bien hecho.

Y el servidor además se defiende: se probó mandar cada lista corta, una por una. En el Operativo, **11 de 14 listas** rechazan el guardado con *«No se guardó nada: el formulario llegó incompleto»* y **no cambian un solo dato**. En Costos, **5 de 9**.

El problema es cuáles quedan afuera, y qué pasa si alguna vez falta una. Está detallado en la Falla F.

---

## 12. Las migraciones — **CUMPLE**

Se compararon los dos bloques de `Program.cs` columna por columna:

- **19 columnas `Trav*` en el bloque SQLite y las mismas 19 en el de PostgreSQL.** Ninguna de más ni de menos en ninguno de los dos lados.
- **Las 9 tablas `Trav*`** están creadas a mano en los dos bloques.
- Se verificó además que **cada propiedad de los nueve modelos de `Models/Travesias.cs`** esté cubierta en los dos bloques. **No falta ninguna.**

**La columna de hoy, `TravGasto.NotaPropia`, está en los dos** (SQLite línea 169, PostgreSQL línea 657) y en los dos arranca apagada, como dice el comentario. **El próximo deploy no se va a romper por una columna faltante.**

---

# LAS FALLAS

## A. La lista de movimientos de la Caja no cierra contra el total de arriba

**Qué pasa.** Las tarjetas de arriba de la Caja de travesías están bien. Pero si se suma la columna «Entra» menos la columna «Sale» de la lista de movimientos de abajo, **no da el mismo número**. La diferencia es exactamente la plata que ya se liquidó.

**Los números.** Medido hoy, con dos rendiciones liquidadas:

| | |
|---|---|
| Tarjeta «En la caja de las travesías» | $ 6.823.235 |
| Recalculado a mano desde la base | $ 6.823.235 ✔ |
| **Suma de las 20 filas de movimientos** | **$ 7.309.735** |
| **Descuadre** | **$ 486.500** |
| Total liquidado en la base | $ 486.500 |

El descuadre es, al peso, lo liquidado.

**Con qué datos se reproduce.** Cerrar una salida con rendición distinta de cero y liquidarla. Antes de liquidar, la lista cerraba perfecto ($4.351.235 = $4.351.235); después de liquidar quedó $325.000 corta.

**Por qué.** En el total, una rendición se suma de un lado y se resta del otro, así que se anula (como corresponde: la plata no entra ni sale de la caja, cambia de bolsillo). Pero en la lista de movimientos se escribe **una sola línea**, la de Wamani (`Pages/Travesias/Caja.cshtml.cs`, líneas **84–92**, `Monto = l.Monto, Quien = Socio.Wamani`). Falta la pata de Canuto, o bien habría que dejar la rendición fuera de las columnas Entra/Sale, como ya se hace en Compromisos.

**Qué plata está mal y cuánto.** La plata está bien: las tarjetas son correctas y la base también. Lo que está mal es la lista, por el monto de todo lo liquidado.

**Qué tan grave.** **Muestra un número mal, no corrompe datos.** Pero pega justo donde más duele: si Lautaro suma la lista para cuadrarla contra el banco, no le va a cerrar, y es precisamente el control que este módulo existe para que cierre. **Media.**

---

## B. Guardar el operativo con los guías en cero borra todos los «liberados»

**Qué pasa.** Si en una salida se ponen los guías en 0 a mano y después se guarda el operativo, **todos los «guías liberados» de esa salida se borran**, en silencio, y no vuelven al subir los guías de nuevo.

**Con qué datos se reproduce.** En una salida de Iruya con 7 personas:

1. Liberar 2 guías en la cena y 1 en el hospedaje. Guardado: quedan `2` y `1`.
2. Poner los guías a mano en **0**. Los liberados siguen en `2` y `1` (todavía bien).
3. **Guardar el operativo** (cualquier cambio). Los liberados pasan a `0` y `0`.
4. Volver a poner 2 guías: **siguen en `0` y `0`**. Se perdieron.

**Dónde está.** `Pages/Travesias/Operativo.cshtml`, línea **390**: la casilla de liberados sólo se dibuja si `g.Base == BaseCosto.Guia && c.Guias > 0`. Con 0 guías cae al `else` de la línea **399**, que manda un campo oculto con `value="0"`, y el guardado lo toma como «no hay nadie liberado».

**Qué plata está mal y cuánto.** En el ejemplo se perdieron 2 × $20.000 + 1 × $30.000 = **$70.000** de descuentos en esa salida, y el operativo pasa a decir que la salida sale $70.000 **más** de lo que sale. En una salida con muchos liberados puede ser bastante más.

**Qué tan grave.** **Corrompe datos** —borra información cargada a mano, sin aviso y sin vuelta atrás—, pero hace falta pasar por los guías en cero, que no es algo que se haga todos los días. **Media.**

---

## C. «Rehacer desde la plantilla» borra una fila si dos filas del molde se llaman igual

**Qué pasa.** Si en los Costos de una travesía hay **dos filas con el mismo nombre** y en la salida una de las dos tiene plata (o un liberado, o una nota propia), al apretar «🔄 Rehacer desde la plantilla» **la otra desaparece del operativo** y su costo se va de la cuenta.

**Con qué datos se reproduce.** Travesía con tres filas: «Almuerzo» a $10.000, «Almuerzo» a $20.000 y «Cena» a $30.000. Salida con 2 personas:

| | Antes de Rehacer | Después de Rehacer |
|---|---|---|
| Almuerzo ($10.000, con seña) | está | está |
| **Almuerzo ($20.000)** | **está** | **DESAPARECIÓ** |
| Cena ($30.000) | está | está |
| **Total cargado** | **$ 120.000** | **$ 80.000** |

**Qué plata está mal y cuánto.** En el ejemplo se perdieron **$40.000 de $120.000, un tercio del costo de la salida**. Y es plata que se va a pagar igual: el almuerzo del día 2 hay que pagarlo, pero el operativo deja de pedirlo. En una travesía real con un hospedaje de $70.000 y 12 pasajeros serían $840.000 que desaparecen del «falta pagar».

**Dónde está.** `Pages/Travesias/Operativo.cshtml.cs`, el handler `OnPostRehacer` (alrededor de la línea **296**): las filas que se respetan se identifican **por nombre** (`yaEstan = tocadas.Select(g => g.Nombre).ToHashSet()`), y después se vuelven a agregar del molde sólo las que no están en esa lista de nombres. Como las dos filas comparten nombre, con que se respete una alcanza para que la otra nunca se vuelva a agregar. El resto del módulo empareja **por el número de la fila de costo** (`CostoId`), que es lo correcto; este handler es el único que se quedó con el nombre.

**Qué tan grave.** **Corrompe datos y afecta plata directamente.** Atenuante: **hoy las tres travesías reales no tienen ningún nombre repetido** (se verificó), así que la falla está latente, no activa. Pero nada impide crear uno: la pantalla de Costos **no avisa ni bloquea nombres repetidos**, y es fácil que pasen (dos «Almuerzo en marcha» sin el prefijo del día, dos «Hospedaje»). **Alta, por lo que puede costar; baja probabilidad hoy.**

---

## D. Un cobro de más no avisa en ningún lado y le promete esa mitad a Canuto

**Qué pasa.** Si a una reserva se le cobra más de lo que vale, el sistema **no lo marca en ninguna pantalla**: pone el tilde verde de «cobrado» y suma el excedente a la ganancia, con lo cual **el 50 % de Canuto sube**.

**Con qué datos se reproduce.** Una reserva de 1 persona a $1.200.000, con un saldo cargado de $2.000.000 por error (un cero de más):

| | Lo que es | Lo que muestra |
|---|---|---|
| Vendido | $ 1.200.000 | $ 1.200.000 |
| Cobrado | $ 1.951.235 | $ 1.951.235 |
| Falta cobrar | sobra $ 751.235 | **«todo cobrado» ✔ en verde** |
| Ganancia de la salida | $ 1.200.000 | **$ 1.951.235** |
| Le toca a cada uno | $ 600.000 | **$ 975.617** |

**Qué plata está mal y cuánto.** En este caso, **$375.617 de más prometidos a Canuto** (la mitad del excedente). La ficha de la reserva muestra «1 persona(s) · $1.200.000 c/u» y al lado el tilde verde: nada deja ver que entraron $751.235 de más.

**Dónde está.** `Pages/Travesias/Reservas.cshtml`, líneas **301–308**: `falta = r.Total - cob`, y si `falta` no es mayor que cero cae al `else` que escribe «cobrado» en verde. Lo mismo en `Pages/Travesias/Operativo.cshtml`, líneas **79–83** («todo cobrado»). En la cuenta, `Services/TravCalc.cs` línea **196** recorta el faltante con `Math.Max(0m, ...)` —lo cual está bien para no mostrar faltantes negativos— pero el excedente sigue entrando entero en `CobroWamani`, y de ahí a la ganancia y al reparto.

**Qué tan grave.** **Muestra un número mal, y de los caros.** No corrompe nada (el cobro es un dato real, está bien guardado), pero el reparto con Canuto se calcula sobre plata que hay que devolver al cliente. Con un cero de más en una seña, Canuto queda con derecho a la mitad de ese error hasta que alguien lo note a mano. **Alta**, porque es el error más fácil de cometer cargando reservas y el único que no tiene ninguna red.

---

## E. El «Para empatar» de Rentabilidad cambia según dónde quedó el deslizador

**Qué pasa.** En la pantalla de Rentabilidad, el número de «Para empatar» (cuánta gente hace falta para no perder plata) **depende de cuántos guías tenga puestos el simulador en ese momento**, no de la regla. Como los guías suben solos al mover la cantidad de gente, el mismo precio y los mismos costos dan respuestas distintas según dónde quedó el deslizador.

**Los números.** Iruya – Nazareno, con los mismos costos y el mismo precio:

| Dónde está el deslizador | Guías | Dice «Para empatar» | La respuesta correcta |
|---|---|---|---|
| 1 a 6 personas | 1 | **3 personas** ✔ | 3 |
| 7 a 12 personas | 2 | **4 personas** ✘ | 3 |
| 20 o 21 personas | 4 | **6 personas** ✘ | 3 |
| 6 personas, con 4 guías puestos a mano | 4 | **6 personas** ✘ | 3 |

La cuenta correcta para Iruya: con 3 personas la regla manda 1 guía, así que cuesta 3 × $281.500 + $781.500 + $1.500.000 = $3.126.000 y se venden $3.600.000. **Con 3 ya se gana $474.000.** Con 2 se pierden $444.500. El punto de equilibrio es 3, siempre. Pasa lo mismo en las otras dos: Tilcara dice 4, después 5 y después 7 (la correcta es 4); Alto dice 3, después 4 y después 6 (la correcta es 3).

**Qué plata está mal y cuánto.** Ninguna plata guardada: es un número de pantalla. Pero es un número con el que se decide si una salida sale o se cancela. **Con el deslizador en 20, la pantalla dice que hacen falta 6 personas para no perder plata cuando en realidad hacen falta 3** — y con 4 personas vendidas, que la pantalla haría leer como pérdida, Iruya gana **$1.392.500**.

**Dónde está.** `Pages/Travesias/Rentabilidad.cshtml`, la función `empatar(g)` de la línea **237**: recorre de 1 a 60 personas pero **deja los guías fijos** en el valor del momento, en vez de aplicar la regla de uno cada seis en cada paso. Se la llama en la línea **254** con `empatar(guias)`.

El resto del simulador está perfecto: se verificó con un navegador de verdad moviendo la cantidad de gente en las tres travesías, y **los 27 costos, ganancias y mitades coinciden al peso** con la cuenta a mano y con lo que muestra el servidor.

> Hay la misma función, `ParaEmpatar()`, en `Pages/Travesias/Costos.cshtml.cs` línea **57**, con el mismo problema, **pero esa pantalla no la usa**: es código muerto. Junto con `CostoTotal`, `Vendido`, `Ganancia`, `Simular`, `TotalFila` y `CantFila` del mismo archivo, que tampoco se usan desde que el simulador se mudó a Rentabilidad. No afecta a nada; conviene limpiarlo para que nadie lo arregle dos veces.

**Qué tan grave.** **Muestra un número mal.** No toca datos, pero puede hacer cancelar una salida que dejaba plata. **Media.**

---

## F. El candado contra formularios incompletos está incompleto

**Qué pasa.** Los formularios mandan listas paralelas que se emparejan por posición. El servidor se defiende contando que todas las listas midan lo mismo, pero **no cuenta todas**. Las que quedan afuera, si alguna vez llegan cortas, **corren todos los valores un lugar y el sistema guarda igual, diciendo que salió bien**.

**En el Operativo** (`Pages/Travesias/Operativo.cshtml.cs`, líneas **110–116**) se controlan 11 de 14 listas. Quedan afuera **`nota`, `fsena` y `fsaldo`** (la nota y las dos fechas de pago).

Demostración, en una salida con 14 filas, cada una con su propia nota y su propia fecha de seña. Se mandó el formulario con una nota de menos:

| Fila | Nota antes | Nota después |
|---|---|---|
| Hospedaje Tilcara | NOTA-0 | **NOTA-1** |
| Hospedaje Tilcara · guías | NOTA-1 | **NOTA-2** |
| Hospedaje Yuto Pampa | NOTA-2 | **NOTA-3** |
| … | … | … |

**Las 14 notas se corrieron un lugar**, y el sistema contestó «Operativo guardado.». Y encima **13 de las 14 quedaron marcadas como «nota propia de esta salida»**, así que a partir de ahí **ya no vuelven a seguir al molde nunca más**: el arreglo de hoy deja de alcanzarles.

**En los Costos de la travesía** (`Pages/Travesias/Costos.cshtml.cs`, líneas **74–79**) se controlan 5 de 9. Queda afuera **`bas`**, que es «para quién es» la fila, o sea lo que decide toda la cuenta. Es la peor de todas.

Demostración en Tilcara, mandando el formulario con un `bas` de menos:

| | Antes | Después |
|---|---|---|
| Por pasajero | $ 352.000 | **$ 736.250** |
| Por guía | $ 815.000 | **$ 914.000** |
| Fijo del grupo | $ 1.950.000 | **$ 1.468.750** |

Cada hospedaje de pasajeros pasó a ser «por guía» y cada uno de guías a «por pasajero». **El costo por pasajero se duplicó.** El mensaje que mostró la pantalla fue: *«Costos guardados. Todas las salidas de esta travesía ya decían lo mismo.»* Y después **volcó la estructura rota a las 50 filas de todas las salidas abiertas de Tilcara**. (Se restauró a mano al terminar la prueba.) También quedan afuera `nota`, `grupo` y `liberados`.

**Con qué datos se reproduce.** Hay que mandar el formulario con una lista corta. **Hoy el navegador nunca lo hace** —se revisaron los formularios de las cuatro travesías y los 56 operativos y **todos están alineados**, porque cada rama del dibujo manda un valor, aunque sea oculto. Así que **esto no está pasando hoy.**

**Qué tan grave.** **Es el que corrompe datos en silencio**, pero está **latente**: hace falta que un formulario mande una lista corta, y hoy ninguno lo hace. El riesgo es que está a un cambio de distancia: alcanza con que alguien agregue un `disabled` a un `<select name="bas">`, o una rama del dibujo que no mande valor, para que se active sin que nadie se entere —porque **el sistema contesta «guardado» y no deja rastro**. El candado ya existe y ya funciona para las otras listas; lo único que falta es agregar estas cuatro a la cuenta. **Latente, pero de consecuencia alta.**

---

## G. No se puede cambiar de fecha una reserva

**Qué pasa.** Si un cliente quiere pasarse de la salida de mayo a la de junio, **no hay forma de moverlo**. Hay que borrar la reserva y cargarla de nuevo, y al borrarla **se van también todos sus cobros**.

**Con qué datos se reproduce.** Una reserva de 2 personas con $400.000 de seña, y otra salida de la misma travesía disponible. El formulario de «editar el grupo» (`Pages/Travesias/Reservas.cshtml`, líneas **506–528**) deja cambiar titular, personas, precio, teléfono, mail, quién la recibió y la nota, **pero no tiene selector de salida**. Y el handler tampoco lo aceptaría: `OnPostGrupo` (`Pages/Travesias/Reservas.cshtml.cs`, línea **167**) no recibe `fechaId`. Se le mandó igual y la reserva se quedó donde estaba.

**Qué plata está mal y cuánto.** Nada mal calculado. El riesgo es de procedimiento: para mover a alguien de fecha hay que borrar y volver a cargar, y en ese paso se pierden los cobros ya registrados (en el ejemplo, $400.000) junto con sus fechas y sus comprobantes. Quien lo haga tiene que acordarse de volver a cargarlos a mano, uno por uno.

**Qué tan grave.** **Es una molestia, no un error de cuentas** — pero con una trampa adentro: el camino que queda borra plata ya cobrada. Para un cambio de fecha, que en una travesía de montaña pasa seguido, conviene resolverlo. **Baja-media.**

---

## H. Los cobros no quedan firmados

**Qué pasa.** Todas las tablas del módulo guardan quién tocó cada fila y cuándo, menos una: **los cobros**. `TravPago` no tiene las columnas `QuienToco`/`TocadoEl` (`Models/Travesias.cs`, la clase `TravPago`, alrededor de la línea **430**), y `OnPostCobrar` (`Pages/Travesias/Reservas.cshtml.cs`, línea **272**) no llama a `Firmar`.

Se verificó en la base: costos, gastos, reservas y extras tienen firma (`Admin` o `Canuto Trekking`); `TravPagos` sólo tiene las columnas `Id, ReservaId, Tipo, Monto, Fecha, Quien, Nota, Comprobante`. El campo `Quien` dice **a qué cuenta entró la plata**, que es otra cosa: no dice quién la cargó.

**Qué plata está mal y cuánto.** Ninguna. Pero es justo la tabla donde más importa saberlo. El comentario del código lo dice mejor que yo: *«Trabajamos de a dos empresas: el error tiene que tener nombre, no estar prohibido.»* Para los cobros, hoy no lo tiene.

Pasa lo mismo, en menor medida, con la nota de una reserva (`OnPostNota`) y con los datos de los pasajeros (`OnPostPasajeros`): modifican la fila sin actualizar la firma.

**Qué tan grave.** **No muestra ningún número mal.** Es una red de seguridad que falta justo donde el módulo dice que la necesita. **Media**, porque mañana entra a trabajar Canuto y los cobros los van a cargar los dos.

---

## I. Se puede sobrevender una salida sin que nada avise

Se anotaron 21 personas en salidas de 20 cupos, en las tres travesías. **Las tres lo aceptaron** y la plata quedó bien contada (21 pasajeros, 4 guías). Lo único que se muestra es *«21 de 20 cupos (0 libres)»* en el Operativo y en Reservas: ni rojo, ni advertencia, ni mención en el Resumen ni en Fechas. El «0 libres» sale de recortar con `Math.Max(0, ...)` (`Pages/Travesias/Operativo.cshtml` línea **73** y `Pages/Travesias/Reservas.cshtml` línea **259**), así que 20 y 21 se leen igual.

Que acepte pasarse está bien para una agencia chica. Que no avise, no. **Baja** (es una molestia; ningún número está mal), pero fácil de arreglar y evita un dolor de cabeza en la montaña.

---

## J. Los montos negativos entran sin ningún aviso

Se cargó un cobro de **−$50.000**: se guardó sin chistar, y el «falta cobrar» de esa reserva pasó de $1.200.000 a $1.250.000. Como forma de registrar una devolución está bien, pero nada en la pantalla dice que ese renglón es negativo ni lo distingue de un cobro normal. El único control que hay es contra el cero (`if (monto == 0) return`, `Pages/Travesias/Reservas.cshtml.cs` línea **275**), que sí funciona bien.

**Baja.** Conviene al menos que el renglón se vea distinto, o pedir confirmación.

---

# Lo que NO se pudo verificar

Esto es tan importante como lo de arriba.

1. **Producción (Render / PostgreSQL).** Por consigna no se tocó. Todo se probó en SQLite local. La paridad de las migraciones se verificó **leyendo el código**, no corriéndolo: no hay un PostgreSQL en esta máquina, así que las sentencias `ALTER TABLE ... ADD COLUMN IF NOT EXISTS` **nunca se ejecutaron**. Están todas y están bien escritas, pero eso es revisión de código, no una prueba.

2. **Los datos reales que hoy tiene producción.** Como se explicó arriba, la base de prueba es una foto vieja y los costos se cargaron a mano hasta los valores verificados. **Las nueve cifras base coinciden exactamente**, pero la composición fila por fila (qué conceptos, con qué precios y qué notas) puede ser distinta de la de producción. Si hay un error en una fila de costos de producción, esta auditoría no lo iba a encontrar. **Vale la pena recorrer la pantalla de Costos de las tres travesías una vez antes de empezar.**

3. **Las nueve salidas reales de 2027 no se usaron para las simulaciones.** Se dejaron intactas, con cero reservas, para no ensuciarlas. Todo se hizo sobre 47 salidas de prueba creadas aparte (2028 a 2031). Las nueve originales sí se usaron para el control global de $21.721.000, que cerró.

4. **Las migraciones de datos viejos** (`TravSeed.Modernizar` y `PasarAGrupoPorDia`, que pasan las filas del modelo anterior al nuevo) **no se ejercitaron**: en una base nueva no hay filas viejas que convertir. Es código que sólo corre sobre la base de producción, y ahí no se tocó nada.

5. **Dos personas guardando al mismo tiempo.** No se probó. Con Canuto entrando a trabajar mañana es un escenario real: los dos abriendo el mismo operativo y guardando con segundos de diferencia. El módulo no tiene ningún control de versión de fila, así que **lo más probable es que el último que guarda pise al primero sin avisar**. No está verificado, pero conviene tenerlo presente.

6. **El PDF se verificó por su texto, no por cómo se ve.** Los datos están bien (se comprobaron contra la base), pero no se miró el diseño, ni si entra en una hoja, ni cómo queda con 20 pasajeros.

7. **Las pantallas en un navegador de verdad, salvo Rentabilidad.** Casi todo se ejercitó por HTTP, mandando los formularios tal como los manda el navegador. Rentabilidad sí se manejó con un navegador real (por el simulador, que es JavaScript). Lo que **no** se probó haciendo clic: las ventanitas de nota, los botones de subir comprobantes y el botón «↩ volver a la regla». Los guardados que hay detrás sí se probaron todos.

8. **Los avisos de «a confirmar»** (`AConfirmar`) no se ejercitaron: el sistema los borra en cada arranque (`TravSeed.LimpiarAvisos`), tal como pidió Lautaro, así que no hay nada que mostrar.

9. **Subir varios comprobantes a la misma fila.** Se subió uno y anduvo bien (quedó en disco y en la base, y protegió la fila del molde). Que se acumulen dos o tres en la misma fila, como dice el comentario, no se probó.

---

## Resumen en una tabla

| # | Qué | Veredicto |
|---|---|---|
| 1 | Las cuentas base y el control de $21.721.000 | **CUMPLE** |
| 2 | 27 escenarios de 1 a 21 pasajeros, el salto en 7 y el reparto al 50 % | **CUMPLE** |
| 3 | La regla de un guía cada seis y la cajita a mano | **CUMPLE** |
| 4 | Guías liberados | **CUMPLE** |
| 5 | El congelamiento y el volcado del molde | **CUMPLE** |
| 6 | El arreglo de hoy (`NotaPropia`), los tres caminos | **CUMPLE** |
| 7 | Los pagos, la Caja, Compromisos y Teórica vs real | **CUMPLE** (con D y J) |
| 8 | Cerrar y liquidar | **CUMPLE** |
| 9 | El aislamiento contra la caja de Wamani | **CUMPLE** |
| 10 | El usuario de Canuto | **CUMPLE** (con H) |
| 11 | Casos de borde | **CUMPLE** (con C, F y G) |
| 12 | Las migraciones en los dos bloques | **CUMPLE** |
| A | La lista de movimientos de la Caja no cierra | **FALLA** · media |
| B | Con 0 guías se borran los liberados | **FALLA** · media |
| C | «Rehacer» borra una fila con nombres repetidos | **FALLA** · alta (latente hoy) |
| D | Un cobro de más no avisa y sube el 50 % de Canuto | **FALLA** · alta |
| E | El «Para empatar» cambia con el deslizador | **FALLA** · media |
| F | El candado contra formularios incompletos, incompleto | **FALLA** · latente, consecuencia alta |
| G | No se puede cambiar de fecha una reserva | **FALLA** · baja-media |
| H | Los cobros no quedan firmados | **FALLA** · media |
| I | Se puede sobrevender sin aviso | **FALLA** · baja |
| J | Los montos negativos entran sin aviso | **FALLA** · baja |

---

*Auditoría hecha el 29/12/2026 sobre el commit `225c124`, con la aplicación levantada en `http://localhost:5041` y base SQLite local. No se modificó código ni se tocó producción.*
