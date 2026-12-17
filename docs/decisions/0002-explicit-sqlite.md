# ADR-0002: Use explicit SQLite without EF Core

Status: Accepted

Use `Microsoft.Data.Sqlite` and explicit SQL for the MVP. The schema is small, while explicit transactions, pragmas, migrations, and encrypted blob boundaries require close control. EF Core adds little value here and increases dependencies and implicit materialization.

