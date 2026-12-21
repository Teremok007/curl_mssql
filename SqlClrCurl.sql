-- Для просмотра 
--select * from sys.trusted_assemblies

-- Для удаления н енужного ХЕШа
--EXEC sys.sp_drop_trusted_assembly @hash = 0xBFF...

-- Installs (or updates) the CURL schema in the CURRENT database: run it once in every database that needs it
-- (USE <database>; first). Must be run by a sysadmin: it adds a server-wide trusted assembly hash.

-- Enable CLR
sp_configure 'clr enabled', 1;
RECONFIGURE WITH OVERRIDE;
GO

--Drop the functions if they already exist
DROP FUNCTION IF EXISTS CURL.XVERSION
GO
DROP FUNCTION IF EXISTS CURL.XGET
GO
DROP FUNCTION IF EXISTS CURL.XGETEncodingFree
GO
DROP FUNCTION IF EXISTS CURL.XGETVARBINSSL
GO
DROP PROCEDURE IF EXISTS CURL.XGETVarbinRexSSL
GO
DROP PROCEDURE IF EXISTS CURL.XGETREX
GO
DROP PROCEDURE IF EXISTS CURL.XPOST
GO
DROP PROCEDURE IF EXISTS CURL.XPOSTEX
GO
DROP PROCEDURE IF EXISTS CURL.XPOSTREX
GO
DROP PROCEDURE IF EXISTS CURL.XPOSTNOCODING
GO
DROP PROCEDURE IF EXISTS CURL.XPOSTWITHRETRY
GO
DROP PROCEDURE IF EXISTS CURL.XPOSTWITHRETRYEX
GO
DROP PROCEDURE IF EXISTS CURL.XPUTEX
GO
DROP PROCEDURE IF EXISTS CURL.XPUTREX
GO
DROP PROCEDURE IF EXISTS CURL.XPATCHEX
GO
DROP PROCEDURE IF EXISTS CURL.XPATCHREX
GO
DROP PROCEDURE IF EXISTS CURL.XDELETEEX
GO
DROP PROCEDURE IF EXISTS CURL.XDELETEREX
GO
DROP ASSEMBLY IF EXISTS SqlClrCurl;
GO

--Trust the assembly by its SHA2_512 hash. 'clr strict security' (SQL Server 2017+) loads only trusted assemblies,
--and this one is not signed. With the hash the database does not need TRUSTWORTHY ON.
--sys.trusted_assemblies is server-wide: one hash serves every database on this server that has the same DLL.
--Old hashes are NOT removed here, because other databases may still run an older build.
DECLARE @hash VARBINARY(64);
SELECT @hash = HASHBYTES('SHA2_512', BulkColumn)
FROM OPENROWSET(BULK '\\10.7.101.94\Files\DLL\SqlClrCurl8.dll', SINGLE_BLOB) AS dll;

IF @hash IS NULL
    THROW 50000, 'Cannot read \\10.7.101.94\Files\DLL\SqlClrCurl8.dll to compute its hash.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.trusted_assemblies WHERE hash = @hash)
BEGIN
    DECLARE @description NVARCHAR(4000) = N'SqlClrCurl ' + CONVERT(NVARCHAR(19), SYSDATETIME(), 120);
    EXEC sys.sp_add_trusted_assembly @hash = @hash, @description = @description;
END
GO

CREATE ASSEMBLY SqlClrCurl
FROM '\\10.7.101.94\Files\DLL\SqlClrCurl8.dll'
WITH PERMISSION_SET = UNSAFE ;
GO

--Create the schema where CURL modules will be placed (only if it does not exist yet).
IF SCHEMA_ID(N'CURL') IS NULL
    EXEC(N'CREATE SCHEMA CURL');
GO

--Create the function/procedure

-- Installed build, e.g. 'SqlClrCurl8 1.0.0.8':  SELECT CURL.XVERSION();
CREATE FUNCTION CURL.XVERSION ()
RETURNS NVARCHAR(200)
AS EXTERNAL NAME SqlClrCurl.Curl.[Version];
GO

CREATE FUNCTION CURL.XGET (@H NVARCHAR(MAX), @url NVARCHAR(4000))
RETURNS NVARCHAR(MAX)
AS EXTERNAL NAME SqlClrCurl.Curl.Get;
GO
CREATE FUNCTION CURL.XGETEncodingFree (@H NVARCHAR(MAX), @url NVARCHAR(4000))
RETURNS NVARCHAR(MAX)
AS EXTERNAL NAME SqlClrCurl.Curl.GetEncodingFree;
GO

CREATE FUNCTION CURL.XGETVARBINSSL (@H NVARCHAR(MAX), @url NVARCHAR(4000))
RETURNS VARBINARY(MAX)
AS EXTERNAL NAME SqlClrCurl.Curl.GetVarbinSSL;
GO

CREATE PROCEDURE CURL.XGETREX (@H NVARCHAR(MAX), @url NVARCHAR(4000),@response NVARCHAR(MAX) out, @statusCode int out, @statusDescription NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.GetRex;
GO

CREATE PROCEDURE CURL.XGETVarbinRexSSL (@H NVARCHAR(MAX), @url NVARCHAR(4000),@response VARBINARY(MAX) out, @statusCode int out, @statusDescription NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.GetVarbinRexSSL;
GO

CREATE PROCEDURE CURL.XPOST (@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000))
AS EXTERNAL NAME SqlClrCurl.Curl.Post;
GO

CREATE PROCEDURE CURL.XPOSTEX(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000), @response NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.PostEx;
GO

CREATE PROCEDURE CURL.XPOSTREX(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000), @response NVARCHAR(MAX) out, @statusCode int out, @statusDescription NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.PostREx;
GO

-- POST without forcing UTF-8: the body is sent in the server's ANSI code page.
CREATE PROCEDURE CURL.XPOSTNOCODING(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000), @response NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.PostNoCoding;
GO

-- POST with up to 3 attempts, 50 ms apart; every error is printed as a message.
CREATE PROCEDURE CURL.XPOSTWITHRETRY(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000))
AS EXTERNAL NAME SqlClrCurl.Curl.PostWithRetry;
GO

-- Same as XPOSTWITHRETRY, plus the response body in @response ('' if all attempts failed).
CREATE PROCEDURE CURL.XPOSTWITHRETRYEX(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000), @response NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.PostWithRetryEx;
GO

CREATE PROCEDURE CURL.XPUTEX(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000), @response NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.PutEx;
GO

CREATE PROCEDURE CURL.XPUTREX(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000), @response NVARCHAR(MAX) out, @statusCode int out, @statusDescription NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.PutREx;
GO


CREATE PROCEDURE CURL.XDELETEEX(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000), @response NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.[DeleteEx];
GO

CREATE PROCEDURE CURL.XDELETEREX(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000), @response NVARCHAR(MAX) out, @statusCode int out, @statusDescription NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.[DeleteREx];
GO

CREATE PROCEDURE CURL.XPATCHEX(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000), @response NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.PatchEx;
GO

CREATE PROCEDURE CURL.XPATCHREX(@H NVARCHAR(MAX), @d NVARCHAR(MAX), @url NVARCHAR(4000), @response NVARCHAR(MAX) out, @statusCode int out, @statusDescription NVARCHAR(MAX) out)
AS EXTERNAL NAME SqlClrCurl.Curl.PatchREx;
GO

