# RentaFlow

[![CI](https://github.com/Javierszn/RentaFlow/actions/workflows/ci.yml/badge.svg)](https://github.com/Javierszn/RentaFlow/actions/workflows/ci.yml)

Aplicación SaaS para gestionar arrendamientos comerciales en México. Incluye un frontend Angular, una API .NET 8 con SQL Server y una inmobiliaria de demostración en San Luis Potosí. Administra propiedades, unidades, contratos, cargos en MXN, comprobantes, recibos PDF y reportes de cobranza con un PAC simulado para el flujo de CFDI 4.0.

## Vistas principales

![Resumen ejecutivo de RentaFlow con KPIs en MXN, histórico de seis meses y contratos próximos a vencer](docs/screenshots/dashboard.jpg)

| Inicio de sesión | Cobranza y seguimiento |
| --- | --- |
| ![Inicio de sesión de RentaFlow con accesos rápidos demo](docs/screenshots/login.jpg) | ![Tabla de cobranza con estatus de pago, mora y acciones](docs/screenshots/cobranza.jpg) |

| Revisión de comprobantes | Reportes y exportaciones |
| --- | --- |
| ![Modal de revisión de comprobante PDF antes de aprobar o rechazar](docs/screenshots/revision.jpg) | ![Módulo de reportes por fecha, propiedad y estatus con exportación](docs/screenshots/reportes.jpg) |

## Inicio rápido con Docker

Se requiere Docker Compose y un entorno Linux x86-64 para el contenedor de SQL Server. Ejecuta estos comandos desde la raíz del repositorio.

~~~powershell
Copy-Item .env.example .env
docker compose up --build
~~~

En Bash, usa `cp .env.example .env` para el primer paso. Compose inicia SQL Server 2022, espera a que la API aplique la migración y cargue la demo, y sirve el frontend con Nginx. El navegador usa `/api/` en el mismo origen. Los volúmenes `sqldata` y `documents` conservan los datos y comprobantes entre reinicios. [SQL Server 2022 en contenedores](https://learn.microsoft.com/sql/linux/quickstart-install-connect-docker?view=sql-server-ver16)

- [Frontend y login](http://localhost:4200)
- [Swagger UI](http://localhost:8080/swagger/index.html)
- [API en ejecución](http://localhost:8080/health/live)
- [API lista con acceso a la base](http://localhost:8080/health/ready)

### Credenciales de demostración

La pantalla de login incluye accesos rápidos para rellenar los datos de Admin, Accountant y Tenant de oficinas. Usa `d92f079a-5fd9-4c11-8b29-b5828c391843` como `organizationId` al iniciar sesión directamente en Swagger o la API.

| Rol | Correo | Contraseña |
| --- | --- | --- |
| Admin | `admin@rentaflow.demo` | `RentaFlow!Admin2026` |
| Accountant | `contabilidad@rentaflow.demo` | `RentaFlow!Contabilidad2026` |
| Tenant de oficinas | `oficinas@rentaflow.demo` | `RentaFlow!Oficinas2026` |
| Tenant de consultorios | `consultorios@rentaflow.demo` | `RentaFlow!Consultorios2026` |

Envía `POST /api/auth/login` con `organizationId`, `email` y `password`. Copia `accessToken` en **Authorize** de Swagger o usa el encabezado `Authorization: Bearer <accessToken>`. Consulta `/api/dashboard/summary?month=YYYY-MM` con el mes actual en San Luis Potosí. La demo genera sus fechas al inicializar la base e incluye dos propiedades, ocho unidades, dos contratos por vencer en menos de 30 días, comprobantes, un CFDI simulado y seis meses de cobranza de ejemplo.

~~~powershell
$base = 'http://localhost:8080'
$session = Invoke-RestMethod "$base/api/auth/login" -Method Post -ContentType 'application/json' -Body (@{
    organizationId = 'd92f079a-5fd9-4c11-8b29-b5828c391843'
    email = 'admin@rentaflow.demo'
    password = 'RentaFlow!Admin2026'
} | ConvertTo-Json)
$headers = @{ Authorization = "Bearer $($session.accessToken)" }
$month = Get-Date -Format 'yyyy-MM'
Invoke-RestMethod "$base/api/dashboard/summary?month=$month" -Headers $headers
~~~

## Frontend y roles

| Rol | Pantalla inicial | Acciones |
| --- | --- | --- |
| Admin | `/dashboard` | Genera cargos, administra y renueva contratos, crea usuarios, registra y elimina gastos, configura la organización y consulta la auditoría. |
| Accountant | `/dashboard` | Consulta contratos e indicadores, registra pagos, cargos extraordinarios y gastos, revisa comprobantes y exporta reportes. |
| Tenant | `/portal` | Consulta sus contratos y saldos, sube comprobantes, revisa el estatus de sus facturas y descarga recibos de pagos o abonos. |

- **Cobranza** (`/billing`) muestra el total, el importe abonado y el saldo de cada cargo. Admin y Accountant registran un pago de oficina o revisan un comprobante con un monto editable. El historial muestra fecha, método, referencia y notas. El CFDI simulado se timbra después de liquidar el cargo.
- **Reportes** (`/reports`) ofrece filtros de Hoy, Ayer, Últimos 7 días, Este mes, Mes pasado, Rango personalizado e Histórico. La vista pagina el detalle, calcula los totales del filtro completo y descarga archivos CSV, Excel y PDF.
- **Contratos** (`/contracts`) permite editar, terminar y renovar según el estado del contrato. Para renovar, el formulario propone un año a partir del día siguiente al vencimiento (o desde hoy si ya venció) y muestra la renta ajustada antes de guardar.
- **Usuarios** (`/users`) permite a Admin crear cuentas de Admin, Accountant y Tenant. El registro requiere un mínimo de 12 caracteres y un máximo de 72 bytes UTF-8. Vincula una cuenta Tenant en **Inmuebles → Arrendatarios → Cuenta del portal**.
- **Gastos** (`/expenses`) aparece cuando Admin activa el control de gastos en **Mi perfil → Organización**. Incluye filtros por fecha, propiedad y categoría. La demo incluye cinco gastos de San Luis Potosí.
- **Mi perfil** (`/profile`) permite a los tres roles actualizar su nombre, subir o quitar un avatar privado y cambiar su contraseña. Admin también administra el nombre y RFC de la inmobiliaria y el control de gastos.
- **Copiloto IA** abre una consulta rápida para Admin y Accountant en cualquier pantalla autenticada. Usa los datos actuales de su organización.

La sesión se conserva durante la vida de la pestaña y el frontend comparte una sola renovación ante respuestas 401 concurrentes.

## Arquitectura

~~~mermaid
flowchart LR
    Client["Angular / Nginx"] --> API["RentaFlow.Api<br/>JWT, RBAC y ProblemDetails"]
    Swagger["Swagger"] --> API
    API --> Application["RentaFlow.Application<br/>Casos de uso, DTO y puertos"]
    Application --> Domain["RentaFlow.Domain<br/>Entidades y reglas"]
    API --> Infrastructure["RentaFlow.Infrastructure<br/>EF Core, archivos, PAC y PDF"]
    Infrastructure --> Application
    Infrastructure --> SQL[("SQL Server")]
    Infrastructure --> Files[("Volumen privado")]
    Tests["RentaFlow.Tests<br/>xUnit y WebApplicationFactory"] --> API
    Tests --> Domain
~~~

- **Aislamiento.** Los filtros globales de EF Core toman la organización del JWT validado o de un ámbito explícito de trabajo interno. Las claves primarias y foráneas de negocio incluyen `OrganizationId`. El interceptor verifica la organización de cada escritura. Los arrendatarios acceden únicamente a contratos vinculados con su usuario y a los cargos y documentos de esos contratos. Un ID ajeno devuelve `404`. [Filtros globales de EF Core](https://learn.microsoft.com/ef/core/querying/filters)
- **Sesiones.** BCrypt con costo 12, JWT de 20 minutos por defecto y refresh tokens aleatorios de 256 bits persistidos con hash SHA-256. Cada renovación rota el refresh token dentro de su sesión. La reutilización de un token ya rotado y el logout revocan la familia. El cliente debe reemplazar el refresh token al renovar. El access token sigue sujeto a su vencimiento y a la validación del usuario y la organización en cada solicitud.
- **Concurrencia e idempotencia.** SQL Server usa `rowversion` en contratos, cargos, unidades, usuarios y refresh tokens. Un índice filtrado reserva como máximo un contrato `Active` o `ExpiringSoon` por unidad. El índice único `(ContractId, BillingPeriod)` se aplica a cargos `MonthlyRent`. La renovación conserva ambos contratos, cambia la reserva en una transacción y admite una sola renovación por contrato. [Concurrencia optimista en EF Core](https://learn.microsoft.com/ef/core/saving/concurrency)
- **Auditoría y observabilidad.** El `SaveChangesInterceptor` agrega los cambios de contratos, cargos, pagos, facturas, gastos y configuración de la organización a la misma transacción. Registra el actor, los valores anteriores y nuevos y la fecha UTC. Los procesos de sistema registran actor vacío. Serilog escribe JSON estructurado y devuelve `X-Correlation-Id` en la respuesta. Los errores de API usan `application/problem+json`.
- **Archivos.** Los comprobantes se guardan en el volumen privado bajo la organización y una clave GUID. La API coteja extensión y firma básica, limita el contenido a 5 MiB y sirve la descarga como adjunto. El acceso se valida antes de abrir el archivo. El respaldo operativo debe incluir el volumen y la base.
- **Calendario e importes.** El calendario de cobro usa `America/Mexico_City`. Se cobra el mes completo si el contrato vigente cubre parte del periodo. El vencimiento del primer cargo respeta la fecha de inicio y la mora se aplica una vez al cargo pendiente después de vencer. La mora porcentual usa la renta base emitida, con redondeo a dos decimales. Los cambios de renta y mantenimiento afectan los cargos nuevos y la regla de mora se evalúa con los términos vigentes cuando el cargo vence.
- **Indicadores.** El ingreso esperado del dashboard incluye renta y mantenimiento emitidos o previstos, más cargos extraordinarios emitidos. La cobranza suma los abonos y pagos acumulados de los cargos de cada mes. El saldo vencido suma el importe restante de cargos cuya fecha de vencimiento ya pasó. La ocupación se expresa como porcentaje de unidades rentables a la fecha de corte. Los conteos a 30 y 60 días se calculan desde hoy.
- **Pagos.** El nuevo registro `ChargePayment` guarda cada transacción en la misma operación que el acumulado y el estado del cargo, con `rowversion` para resolver escrituras concurrentes. La migración `ChargePaymentsAndReportFilters` reconstruye un pago por cargo previamente liquidado con la fecha y el revisor registrados.

## API

| Operación | Ruta | Permisos |
| --- | --- | --- |
| Inicio de sesión y rotación | `POST /api/auth/login`, `POST /api/auth/refresh` | Público, con límite de solicitudes |
| Perfil y organización de la sesión | `GET /api/auth/session` | Usuario autenticado |
| Cierre de sesión | `POST /api/auth/logout` | Usuario autenticado |
| Usuarios | `GET/POST /api/users` | Admin |
| Propiedades, unidades y arrendatarios | `/api/properties`, `/api/properties/{id}/units`, `/api/lease-tenants` | Lectura Admin y Accountant, escritura Admin |
| Consultar contratos | `GET /api/contracts`, `GET /api/contracts/{id}` | Staff y Tenant con contrato propio |
| Administrar contratos | `POST /api/contracts`, `PUT /api/contracts/{id}/terms`, `POST /api/contracts/{id}/terminate` | Admin |
| Renovar contrato | `POST /api/contracts/{id}/renew` | Admin |
| Consultar cargos | `GET /api/charges`, `GET /api/charges/{id}` | Staff y Tenant con cargo propio |
| Crear cargo extraordinario y aplicar mora manual | `POST /api/charges/extraordinary`, `POST /api/charges/{id}/late-fee` | Staff |
| Subir o descargar comprobante | `POST/GET /api/charges/{id}/receipt` | Staff y Tenant con cargo propio |
| Revisar pago | `POST /api/charges/{id}/approve`, `POST /api/charges/{id}/reject` | Admin y Accountant |
| Registrar pago directo e historial | `POST/GET /api/charges/{id}/payments` | Admin y Accountant |
| Ejecutar ciclo mensual | `POST /api/billing/run-cycle` | Admin de la organización actual |
| Emitir CFDI simulado | `POST /api/charges/{id}/invoice` | Admin y Accountant |
| Descargar documentos | `GET /api/charges/{id}/payment-receipt`, `GET /api/charges/{id}/invoice/xml` | Staff y Tenant con cargo propio |
| Recordatorio por WhatsApp | `GET /api/charges/{id}/whatsapp` | Admin y Accountant |
| Dashboard y corte mensual | `GET /api/dashboard/summary?month=YYYY-MM`, `GET /api/reports/monthly-cut?month=YYYY-MM` | Admin y Accountant |
| Consultar reporte flexible | `GET /api/reports/charges` | Admin y Accountant |
| Exportar reporte flexible | `GET /api/reports/charges/export?format=csv\|xlsx\|pdf` | Admin y Accountant |
| Auditoría | `GET /api/audit?entityId={id}` | Admin |
| Configuración de la organización | `GET /api/organization/settings`, `PUT /api/organization/settings` | Lectura Staff, escritura Admin |
| Gastos | `GET/POST /api/expenses`, `DELETE /api/expenses/{id}` | Lectura y registro Staff, eliminación Admin |
| Perfil y contraseña | `GET/PUT /api/profile`, `PUT /api/profile/password` | Usuario autenticado |
| Avatar privado | `GET/POST/DELETE /api/profile/avatar` | Usuario autenticado, solo su avatar |
| Copiloto IA | `POST /api/assistant/ask` | Staff, con límite de solicitudes |

Staff agrupa a Admin y Accountant. Los listados aceptan `page` y `size`, con un máximo de 100 registros por página. Los CFDI XML son simulados y carecen de validez fiscal. [CFDI 4.0 del SAT](https://wwwmatnp.sat.gob.mx/cs/Satellite?blobcol=urldata&blobkey=id&blobtable=MungoBlobs&blobwhere=1705376463223&ssbinary=true#page=1)

### Pagos y comprobantes

`POST /api/charges/{id}/payments` recibe `amount` en MXN, `method` (`Transfer`, `Cash`, `Card` o `Check`) y, si se proporcionan, `reference` (100 caracteres), `notes` (300) y `paidOn` (`YYYY-MM-DD`, fecha local hasta hoy). Devuelve el cargo con `paidAmount`, `balanceRemaining` y `lastPaymentAt`. Si el saldo restante es positivo pasa a `PartiallyPaid`. Al liquidarse pasa a `Paid`. El historial de pagos incluye las notas y lo consulta Staff.

La subida de un comprobante usa `multipart/form-data` con un campo `file` y pasa el cargo a `UnderReview`. La aprobación acepta opcionalmente `amount`, `method` y `reference`. Una solicitud de aprobación con cuerpo vacío liquida el saldo como transferencia. El rechazo acepta `{"reason":"..."}`. Se puede volver a subir un comprobante después de un rechazo o un abono parcial. El recibo PDF está disponible desde el primer pago registrado y muestra el desglose y el saldo restante.

### Filtros y descargas de cargos

`GET /api/charges` acepta `from`, `to`, `dateField`, `propertyId` y `status` junto con los filtros existentes `month` y `contractId`. Los endpoints de reportes usan los mismos filtros de fecha, propiedad y estado. Las fechas son inclusivas, se envían como `YYYY-MM-DD` y usan el calendario de Ciudad de México.

| `dateField` | Fecha que se compara |
| --- | --- |
| `dueDate` (predeterminado) | Vencimiento del cargo. |
| `paidAt` | Fecha del último pago o abono registrado en el cargo. |
| `billingPeriod` | Primer día del mes del periodo. |

Sin `from` ni `to`, el reporte incluye el histórico. Puedes enviar un solo límite o un rango completo. Cada fila muestra el importe total, el monto abonado acumulado y el saldo actual del cargo. El resumen suma esos importes para todos los cargos que cumplen los filtros. Si envías `page` o `size`, solo se pagina el detalle. La descarga incluye el filtro completo.

El CSV usa UTF-8 con BOM y escapa texto con prefijos de fórmula. Excel incluye las hojas **Resumen** y **Detalle**, importes numéricos en MXN y una fila de totales. El PDF incluye los filtros aplicados, los totales y una tabla imprimible. Las exportaciones identifican el tipo y concepto de cada cargo.

### Cargos extraordinarios y renovaciones

`POST /api/charges/extraordinary` recibe `contractId`, `billingPeriod` (`YYYY-MM`), `dueDate`, `concept` (120 caracteres), `description` (opcional, 400 caracteres) y `amount` positivo en MXN. Se pueden registrar varios cargos del mismo contrato y periodo. El ciclo mensual solo crea rentas y marca vencidos los cargos extraordinarios pendientes. Staff puede aplicar una sola mora manual a un saldo vencido mediante `POST /api/charges/{id}/late-fee` con `amount`.

`POST /api/contracts/{id}/renew` recibe `startDate`, `endDate` y, opcionalmente, `increasePercentage` entre 0 y 100 o un objeto `terms`. Conserva unidad y arrendatario. Para un contrato activo o por vencer, la fecha efectiva de cierre es el menor valor entre su fin original y el día previo al nuevo inicio. Si el contrato venció, su unidad debe seguir disponible. Si ambos contratos cubren días del mes de transición, la renta completa de ese mes corresponde al anterior y la nueva renta mensual se cobra desde el siguiente periodo.

### Gastos y perfil

`trackExpenses` viene desactivado para las organizaciones nuevas. Al activarlo, se habilita el listado de gastos y las métricas `expensesTotal` y `netIncome`. `GET /api/expenses` filtra por `from`, `to`, `propertyId` y `category`. El dashboard y los reportes aplican el rango y propiedad a `expenseDate`. Los gastos generales se incluyen con el filtro de todas las propiedades. La utilidad neta es la cobranza acumulada del corte menos los gastos del rango.

`POST /api/profile/avatar` recibe un campo multipart `file` con un JPG o PNG de hasta 2 MiB. `PUT /api/profile/password` recibe `currentPassword` y `newPassword`. La nueva contraseña acepta entre 12 y 72 bytes UTF-8. Tras cambiarla, se invalidan los JWT y refresh tokens anteriores del usuario y la aplicación lo lleva al login.

En **Mi perfil → Organización**, Admin puede configurar `contactWhatsApp` con 10 dígitos de México y prefijo `52` o `+52` opcional. El portal muestra el enlace de su propia organización. Envía `null` para retirar el contacto.

### Copiloto IA

El modo local es gratuito y funciona sin credenciales. Acepta preguntas sobre deuda y cartera vencida, contratos por vencer o cerrados en un horizonte de 30 o 60 días, ingresos y gastos, unidades disponibles y borradores de recordatorio. Indica un periodo `YYYY-MM` o escribe «mes pasado» al consultar saldos o finanzas. El endpoint recibe `{"question":"¿Quién debe este mes?"}` y devuelve los datos calculados en la organización de la sesión.

| Variable de entorno de la API | Variable en `.env` para Compose | Valor |
| --- | --- | --- |
| `Assistant__Provider` | `ASSISTANT_PROVIDER` | `None` (predeterminado), `Gemini` u `OpenAI` |
| `Assistant__ApiKey` | `ASSISTANT_API_KEY` | Clave privada del proveedor |
| `Assistant__Model` | `ASSISTANT_MODEL` | Identificador de un modelo disponible en la cuenta |

Al activar un proveedor, la API envía el tema y las métricas agregadas para redactar la introducción de las consultas reconocidas. Cuando el modo local no reconoce la consulta, envía su texto al proveedor para obtener una etiqueta de intención y ejecuta la consulta correspondiente en RentaFlow. Las filas de la base y los datos de contacto permanecen en RentaFlow. Si el proveedor falla o devuelve una etiqueta inválida, se muestra el resultado local o la ayuda. [OpenAI Responses](https://platform.openai.com/docs/api-reference/responses/create) · [Gemini generateContent](https://ai.google.dev/api/generate-content)

## Desarrollo y verificación

Para desarrollo sin Docker instala el SDK .NET 8 indicado en `global.json`, Node.js 24.15+ o 26 y una instancia local de SQL Server. Abre dos terminales en la raíz del repositorio. En la primera, ajusta la conexión a tu instancia y arranca la API.

~~~powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__SqlServer = 'Server=.\SQLEXPRESS;Database=RentaFlowDev;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
dotnet run --project backend/RentaFlow.Api -- --urls http://localhost:8080
~~~

En la segunda terminal arranca Angular. El proxy de desarrollo redirige `/api/` a la API del puerto 8080.

~~~powershell
cd frontend
npm ci
npm start
~~~

Abre [RentaFlow](http://localhost:4200) y [Swagger](http://localhost:8080/swagger/index.html). Ejecuta las verificaciones del frontend desde `frontend/` y las de .NET desde la raíz.

~~~text
npm test
npm run build
dotnet build
dotnet test
~~~

La suite usa SQLite relacional y bases aisladas por defecto. Para ejecutar las mismas pruebas de integración con SQL Server, define `RENTAFLOW_TEST_SQLSERVER` con una conexión a una instancia de pruebas que permita crear y eliminar las bases temporales `RentaFlow_Test_*`. En SQL Server la suite aplica la migración real a cada base temporal.

~~~powershell
dotnet tool restore
dotnet ef migrations script --idempotent --project backend/RentaFlow.Infrastructure --startup-project backend/RentaFlow.Api
~~~

La migración `WorkspaceOperationsAndProfile` clasifica los cargos existentes como renta mensual, agrega el índice filtrado y crea el esquema de gastos, renovación y perfil. En una demo ya inicializada, activa el módulo de gastos y agrega los ejemplos una sola vez.

## Configuración de despliegue

- Usa `ASPNETCORE_ENVIRONMENT=Production`, una conexión propia en `ConnectionStrings__SqlServer` y un `Jwt__SigningKey` aleatorio de al menos 32 bytes codificado en base64. Configura los orígenes web explícitos con `Cors__Origins__0` y sucesivos. Sirve HTTPS en el proxy y registra sus IP de confianza con `ReverseProxy__KnownProxies__0` y sucesivos si reenvía identidad de red.
- Aplica las migraciones desde un único proceso de despliegue. Puedes usar el script idempotente o habilitar temporalmente `Database__ApplyMigrations=true` en una sola instancia. Mantén `Database__SeedDemo=false`.
- Aprovisiona una organización y su primer administrador con `Database__Bootstrap__OrganizationId`, `Name`, `TaxId`, `AdminName`, `AdminEmail` y `AdminPassword`, todos bajo el prefijo `Database__Bootstrap__`. Retira esas variables del servicio después de aprovisionarla.
- Configura `FileStorage__Root` en un volumen persistente y privado. Si replicas la API, comparte ese volumen entre instancias o proporciona una implementación de `IFileStorageService` con almacenamiento compartido.
- `Billing__IntervalMinutes` controla el ciclo automático, que ejecuta su primera pasada al cumplirse el intervalo. `Billing__Enabled=false` desactiva el programador y conserva el endpoint administrativo.
- Configura `QuestPDF__License` para tu licencia. El adaptador registrado de `IPacBillingService` emite exclusivamente CFDI simulados. Una integración fiscal requiere un PAC autorizado y su flujo de certificación. [Licencias de QuestPDF](https://www.questpdf.com/license/configuration.html) · [Certificación de CFDI del SAT](https://wwwmat.sat.gob.mx/articulo/99662/articulo-29-a)

