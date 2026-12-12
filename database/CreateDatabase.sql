-- Run in SSMS with a SQL Server account authorized to create databases.
USE [master];
GO
IF DB_ID(N'CafeFlow') IS NULL
    CREATE DATABASE [CafeFlow];
GO
USE [CafeFlow];
GO
-- Execute Schema.sql next in this database, or use the application --init-db
-- command to create the schema, provision roles, and bootstrap the administrator.
