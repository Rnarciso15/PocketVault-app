// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { mountDashboard } from "../admin/dashboard.js";

const root = document.getElementById("admin-app");
if (root) mountDashboard(root);
