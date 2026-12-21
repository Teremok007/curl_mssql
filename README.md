# SqlClrCurl — HTTP-запросы из T-SQL

SQL CLR-сборка для Microsoft SQL Server: функции и процедуры схемы `CURL`, которые выполняют HTTP(S)-запросы
GET, POST, PUT, PATCH и DELETE прямо из T-SQL. Основана на примере `SqlClrCurl` из
[Microsoft sql-server-samples](https://github.com/microsoft/sql-server-samples).

- .NET Framework 4.7.2, один класс `Curl` в [Curl.cs](Curl.cs)
- Скрипт установки: [SqlClrCurl.sql](SqlClrCurl.sql)
- Требуется SQL Server 2017 или новее (скрипт использует `sys.sp_add_trusted_assembly` и `DROP ... IF EXISTS`)

## Быстрый пример

```sql
-- GET, ответ строкой
SELECT CURL.XGET(N'Accept: application/json', N'https://api.example.com/items?id=1');

-- POST JSON с кодом ответа
DECLARE @resp NVARCHAR(MAX), @code INT, @descr NVARCHAR(MAX);
EXEC CURL.XPOSTREX
     @H   = N'Content-Type: application/json|Authorization: Bearer <token>',
     @d   = N'{"name":"test"}',
     @url = N'https://api.example.com/items',
     @response = @resp OUT, @statusCode = @code OUT, @statusDescription = @descr OUT;
SELECT @code AS code, @descr AS descr, @resp AS response;

-- Скачать файл
DECLARE @file VARBINARY(MAX) = CURL.XGETVARBINSSL(NULL, N'https://example.com/file.pdf');

-- Какая сборка установлена в этой базе
SELECT CURL.XVERSION();   -- например, 'SqlClrCurl8 1.0.0.8'
```

## Параметры

| Параметр | Тип | Что передавать |
|---|---|---|
| `@H` | `NVARCHAR(MAX)` | Заголовки запроса через `\|`: `N'Имя: значение\|Имя2: значение2'`. Можно `NULL` или `''`. |
| `@d` | `NVARCHAR(MAX)` | Тело запроса. **Обязательно** для POST/PUT/PATCH/DELETE, `NULL` даёт ошибку. Для DELETE без тела передавайте `''`. |
| `@url` | `NVARCHAR(4000)` | Адрес, `http://` или `https://`. |
| `@response` | `OUT` | Тело ответа. |
| `@statusCode` | `INT OUT` | Код ответа, см. [Коды ответа](#коды-ответа-в-rex-процедурах). |
| `@statusDescription` | `NVARCHAR(MAX) OUT` | Описание ответа или ошибки. |

## Функции и процедуры

### Функции

| Объект | Возвращает | Что делает |
|---|---|---|
| `CURL.XVERSION()` | `NVARCHAR(200)` | Имя и версия установленной сборки. |
| `CURL.XGET(@H, @url)` | `NVARCHAR(MAX)` | GET, ответ в UTF-8. |
| `CURL.XGETEncodingFree(@H, @url)` | `NVARCHAR(MAX)` | GET, ответ в ANSI-кодировке сервера. |
| `CURL.XGETVARBINSSL(@H, @url)` | `VARBINARY(MAX)` | GET, ответ как есть, байтами. Таймаут 3 секунды. |

Ошибка в функции (код 4xx/5xx, таймаут, неверный адрес) прерывает запрос T-SQL с ошибкой.
Чтобы получить код и тело ответа с ошибкой, используйте процедуры `*REX`.

### Процедуры

| Процедура | Метод | Параметры | Особенности |
|---|---|---|---|
| `CURL.XGETREX` | GET | `@H, @url, @response OUT, @statusCode OUT, @statusDescription OUT` | Ответ строкой, UTF-8 |
| `CURL.XGETVarbinRexSSL` | GET | то же, `@response VARBINARY(MAX)` | Ответ байтами, таймаут 3 с |
| `CURL.XPOST` | POST | `@H, @d, @url` | Ответ выводится сообщением `Request is executed. ...` |
| `CURL.XPOSTEX` | POST | `@H, @d, @url, @response OUT` | |
| `CURL.XPOSTREX` | POST | `@H, @d, @url, @response OUT, @statusCode OUT, @statusDescription OUT` | |
| `CURL.XPOSTNOCODING` | POST | `@H, @d, @url, @response OUT` | Тело в ANSI-кодировке сервера, а не в UTF-8 |
| `CURL.XPOSTWITHRETRY` | POST | `@H, @d, @url` | До 3 попыток через 50 мс, ошибки выводятся сообщениями |
| `CURL.XPOSTWITHRETRYEX` | POST | `@H, @d, @url, @response OUT` | То же, ответ в `@response` (`''`, если все попытки неудачны) |
| `CURL.XPUTEX` / `CURL.XPUTREX` | PUT | как `XPOSTEX` / `XPOSTREX` | |
| `CURL.XPATCHEX` / `CURL.XPATCHREX` | PATCH | как `XPOSTEX` / `XPOSTREX` | |
| `CURL.XDELETEEX` / `CURL.XDELETEREX` | DELETE | как `XPOSTEX` / `XPOSTREX` | `@d` обязателен, можно `''` |

### Коды ответа в REX-процедурах

| Ситуация | `@statusCode` | `@statusDescription` | `@response` |
|---|---|---|---|
| Успех | `200` (всегда 200, даже если сервер вернул 201 или 204) | `Success` | Тело ответа |
| Сервер вернул ошибку (4xx, 5xx) | Код сервера | Описание от сервера | Тело ответа с ошибкой (UTF-8) |
| Сетевая ошибка (таймаут, DNS, отказ в соединении) | `0` | `Timeout: The operation has timed out` и т. п. | `''` |
| Другая ошибка в `XPOSTREX`, `XPUTREX`, `XPATCHREX`, `XDELETEREX` | `0` | Текст ошибки | Текст ошибки |

В `XGETREX` и `XGETVarbinRexSSL` прочие ошибки (например, неверный адрес) прерывают запрос с ошибкой T-SQL.

## Что важно знать

- **Сертификаты HTTPS не проверяются.** Принимается любой сертификат, в том числе самоподписанный.
  Включены TLS 1.0, 1.1 и 1.2.
- **Кодировка.** POST/PUT/PATCH/DELETE отправляют тело в UTF-8, кроме `XPOSTNOCODING` и `XPOSTWITHRETRY(EX)`:
  они отправляют в ANSI-кодировке сервера (на русской Windows это Windows-1251). Ответ декодируется по `charset`
  из заголовка `Content-Type`, а если его нет, то в той же кодировке, что и запрос.
- **Экранирование URL.** Все объекты, кроме `XGETVARBINSSL` и `XGETVarbinRexSSL`, экранируют адрес сами: пробелы
  и кириллица кодируются автоматически. Уже закодированные последовательности `%XX` будут закодированы повторно
  (`%20` → `%2520`), поэтому передавайте адрес в обычном виде.
- **Заголовки в `XGETVARBINSSL` и `XGETVarbinRexSSL`.** Из «служебных» заголовков можно передать только
  `Content-Type`. `Accept`, `User-Agent`, `Referer`, `Host` и подобные вызовут ошибку.
- **Прокси.** `XGETVARBINSSL`, `XGETVarbinRexSSL` и POST/PUT/PATCH/DELETE (кроме `XPOSTWITHRETRY*`) используют системный
  прокси учётной записи службы SQL Server с её учётными данными. `XGET`, `XGETEncodingFree` и `XPOSTWITHRETRY*` прокси не используют.
  Настройки системного прокси читаются один раз при загрузке сборки: после их изменения сборку нужно перезагрузить
  (например, переустановить скрипт или перезапустить SQL Server). Если прочитать их не удалось, сборка продолжает
  работать, а запросы уходят без явной настройки прокси.
- **User-Agent.** POST/PUT/PATCH/DELETE (кроме `XPOSTWITHRETRY*`) отправляют фиксированный User-Agent Firefox.
- **Сообщения.** При HTTPS-запросах через POST/PUT/PATCH/DELETE выводится сообщение `Secure Http request.`
- **Таймауты.** Это не один общий предел на весь запрос, а несколько отдельных:
  - **Подключение** (включая ожидание свободного соединения, DNS и TLS) и отправка заголовков — отдельный таймаут.
  - **Ожидание ответа** — ещё один такой же таймаут.
  - **Чтение и запись тела** ограничены на **каждую** операцию, а не на всё тело: если сервер отдаёт ответ
    медленно, по кусочку, запрос может длиться сколько угодно.

  | Объекты | Подключение | Ожидание ответа | Каждая операция с телом | Обычно не дольше | Таймаут команды (не меньше) |
  |---|---|---|---|---|---|
  | POST/PUT/PATCH/DELETE (`*EX`, `*REX`, `XPOST`, `XPOSTNOCODING`) | 30 с | 30 с | 30 с | ~90 с | **120 с** |
  | `XPOSTWITHRETRY`, `XPOSTWITHRETRYEX` (до 3 попыток) | 30 с | 30 с | 30 с | ~270 с | **300 с** |
  | `XGET`, `XGETEncodingFree`, `XGETREX` | 100 с вместе с ожиданием ответа | — | 300 с | ~100 с | **150 с** |
  | `XGETVARBINSSL`, `XGETVarbinRexSSL` | 3 с вместе с ожиданием ответа | — | 300 с | ~3 с + чтение | **60 с** для небольших файлов |

  У GET тело не отправляется, поэтому подключение и ожидание ответа ограничены одним общим таймаутом.
  «Обычно не дольше» — это сумма таймаутов на подключение, отправку и ожидание ответа для небольшого тела, которое
  приходит без пауз. Таймаут команды у вызывающей стороны (приложения, задания SQL Agent) должен быть **больше**: если SQL
  Server прервёт сеанс посреди HTTP-запроса, он может выгрузить сборку целиком
  (`AppDomain ... was unloaded by escalation policy`), и упадут все запросы, которые в ней шли. Если такой гарантии
  нет (большие ответы, медленный сервер), ставьте у команды таймаут `0`, то есть без ограничения.
- **Одновременные соединения.** До 20 одновременных соединений с одним сервером (по умолчанию в .NET Framework — 2).
  Все сеансы базы делят эти соединения: запросы сверх лимита ждут в очереди, и это ожидание входит в таймаут.
  Через прокси лимит считается на сам прокси, то есть общий для всех адресов.
- **Без `Expect: 100-continue`.** POST/PUT/PATCH/DELETE отправляют тело сразу, не ожидая ответа `100 Continue`.
- **Повторы `XPOSTWITHRETRY*`.** Повтор после таймаута может создать дубль: сервер мог успеть выполнить первый запрос.
  Для запросов, которые что-то создают (например, ТТН), используйте `XPOSTREX` и решайте о повторе сами.
- **Запрос блокирует сеанс.** Пока идёт HTTP-запрос, сеанс SQL Server ждёт. Не вызывайте эти процедуры внутри
  транзакций, которые держат блокировки.

## Сборка

Visual Studio: открыть `SqlClrCurl.sln`, конфигурация **Release**, Build. Или из командной строки:

```powershell
& "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe" SqlClrCurl.sln /t:Rebuild /p:Configuration=Release
```

Результат: `bin\Release\SqlClrCurl8.dll`.

Сборка детерминированная (`<Deterministic>true</Deterministic>`): из одного и того же кода всегда получается
побайтно одинаковая DLL с тем же хэшем. Поэтому пересборка без изменений не добавляет на сервер новый доверенный хэш.

### Новая версия

Каждая версия получает своё имя файла (`SqlClrCurl5`, `SqlClrCurl6`, `SqlClrCurl7`, `SqlClrCurl8`, …). Для новой версии поменяйте:

1. `<AssemblyName>` в [SqlClrCurl.csproj](SqlClrCurl.csproj);
2. `AssemblyTitle`, `AssemblyVersion` и `AssemblyFileVersion` в [Properties/AssemblyInfo.cs](Properties/AssemblyInfo.cs);
3. имя DLL в [SqlClrCurl.sql](SqlClrCurl.sql) (три места: `OPENROWSET`, `THROW`, `CREATE ASSEMBLY`).

Имя сборки внутри SQL Server всегда `SqlClrCurl`, от имени файла оно не зависит.

## Установка

1. Скопировать `bin\Release\SqlClrCurl8.dll` в `\\10.7.101.94\Files\DLL\`.
2. В **каждой** базе, где нужна схема `CURL`, выполнить `USE <база>;` и запустить `SqlClrCurl.sql`.
   Запускать должен **sysadmin**.
3. Проверить: `SELECT CURL.XVERSION();`

Скрипт можно запускать повторно: он удаляет старые объекты и сборку, а схему `CURL` создаёт, только если её нет.

### Доверие к сборке

Начиная с SQL Server 2017 включён параметр `clr strict security`: загружаются только сборки, которым сервер доверяет.
Сборка не подписана, поэтому скрипт перед `CREATE ASSEMBLY`:

1. читает DLL из сетевой папки и считает её SHA2_512;
2. добавляет хэш в `sys.trusted_assemblies`, если его там ещё нет.

Список доверенных хэшей общий для всего сервера. Старые хэши скрипт **не удаляет**: в другой базе на том же сервере
может работать предыдущая версия, и без своего хэша она перестанет загружаться.

С доверием по хэшу у базы не нужен `TRUSTWORTHY ON`. Если он включён только ради этой сборки, его можно выключить,
когда скрипт отработает во **всех** базах со сборкой. Перед этим проверьте, не зависит ли от него что-то ещё:

```sql
-- другие CLR-сборки в базе (им тоже нужен хэш или подпись)
SELECT name, permission_set_desc FROM sys.assemblies WHERE is_user_defined = 1;
-- модули с EXECUTE AS (могут обращаться к другим базам благодаря TRUSTWORTHY)
SELECT OBJECT_SCHEMA_NAME(object_id) + N'.' + OBJECT_NAME(object_id) AS module
FROM sys.sql_modules WHERE execute_as_principal_id IS NOT NULL;
```

Затем: `ALTER DATABASE <база> SET TRUSTWORTHY OFF;`

### Какая версия где установлена

```sql
-- во всех базах сервера
DECLARE @sql NVARCHAR(MAX);
SELECT @sql = STRING_AGG(CAST(
           N'SELECT ' + QUOTENAME(name, '''') + N' AS db, clr_name FROM ' + QUOTENAME(name)
         + N'.sys.assemblies WHERE name = N''SqlClrCurl''' AS NVARCHAR(MAX)), N' UNION ALL ')
FROM sys.databases
WHERE state_desc = N'ONLINE' AND HAS_DBACCESS(name) = 1;
EXEC (@sql);

-- доверенные хэши на сервере
SELECT description, create_date, hash FROM sys.trusted_assemblies;
```

## Файлы

| Файл | Назначение |
|---|---|
| `Curl.cs` | Весь код сборки |
| `Properties/AssemblyInfo.cs` | Название и версия сборки |
| `SqlClrCurl.csproj`, `SqlClrCurl.sln` | Проект Visual Studio |
| `SqlClrCurl.sql` | Установка в базу данных |
| `SqlClrCurl_.csproj` | Старая копия проекта (.NET 4.6.1), в решение не входит |
