import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import type {
  ActiveInvite,
  AdminUser,
  PlatformSettings,
} from "../../api/types.ts";
import { t } from "../../i18n/index.ts";
import { dashboard } from "../../test/fixtures.ts";
import {
  json,
  mockApi,
  renderApp,
  type ApiRoute,
} from "../../test/renderApp.tsx";

const settings: PlatformSettings = {
  trialDays: 14,
  invoiceDueDays: 7,
  nightlyReportTime: "21:00",
  defaultWorkDays: [1, 2, 3, 4, 5],
};
const admins: AdminUser[] = [
  {
    id: 1,
    name: "Sokhib",
    username: "sokhib",
    role: "owner",
    createdAt: "2026-12-01T05:00:00Z",
    isSelf: true,
  },
];

const cookInvite: ActiveInvite = {
  id: 11,
  type: "cook",
  createdByName: "Sokhib",
  createdAt: "2026-12-05T05:00:00Z",
  expiresAt: "2026-12-12T05:00:00Z",
};
const adminInvite: ActiveInvite = {
  id: 12,
  type: "admin",
  createdByName: "Dilnoza",
  createdAt: "2026-12-06T05:00:00Z",
  expiresAt: "2026-12-13T05:00:00Z",
};

function routes(extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    {
      path: "/api/admin/invites",
      respond: () => json({ items: [adminInvite, cookInvite] }),
    },
    { path: "/api/admin/dashboard", respond: () => json(dashboard) },
    { path: "/api/admin/settings", respond: () => json(settings) },
    { path: "/api/admin/admins", respond: () => json({ items: admins }) },
    { path: "/api/admin/templates", respond: () => json({ items: [] }) },
  ];
}

describe("Invites card", () => {
  it("lists both types with who created them", async () => {
    mockApi(routes());
    renderApp("/settings", "owner");

    const table = await screen.findByRole("table", {
      name: t("invites.table"),
    });
    const adminRow = (await within(table).findByText("Dilnoza")).closest(
      "tr",
    ) as HTMLElement;
    const cookRow = within(table)
      .getByText("Sokhib")
      .closest("tr") as HTMLElement;
    expect(
      within(adminRow).getByText(t("invites.type.admin")),
    ).toBeInTheDocument();
    expect(
      within(cookRow).getByText(t("invites.type.cook")),
    ).toBeInTheDocument();
    expect(
      within(adminRow).getByRole("button", { name: t("invites.revoke") }),
    ).toBeInTheDocument();
  });

  it("asks before it revokes, then sends DELETE and reloads the list", async () => {
    let revoked = false;
    const { calls } = mockApi(
      routes([
        {
          method: "DELETE",
          path: "/api/admin/invites/11",
          respond: () => {
            revoked = true;
            return new Response(null, { status: 204 });
          },
        },
        {
          path: "/api/admin/invites",
          respond: () =>
            json({
              items: revoked ? [adminInvite] : [adminInvite, cookInvite],
            }),
        },
      ]),
    );
    renderApp("/settings", "owner");

    const table = await screen.findByRole("table", {
      name: t("invites.table"),
    });
    const cookRow = (await within(table).findByText("Sokhib")).closest(
      "tr",
    ) as HTMLElement;
    fireEvent.click(
      within(cookRow).getByRole("button", { name: t("invites.revoke") }),
    );

    const confirm = await screen.findByRole("alertdialog");
    expect(calls.some((call) => call.method === "DELETE")).toBe(false);
    fireEvent.click(
      within(confirm).getByRole("button", { name: t("invites.revoke") }),
    );

    await waitFor(() =>
      expect(calls.find((call) => call.method === "DELETE")?.url).toBe(
        "/api/admin/invites/11",
      ),
    );
    await waitFor(() =>
      expect(
        within(
          screen.getByRole("table", { name: t("invites.table") }),
        ).queryByText("Sokhib"),
      ).not.toBeInTheDocument(),
    );
  });

  it("shows an empty state when no invite is open", async () => {
    mockApi(
      routes([
        { path: "/api/admin/invites", respond: () => json({ items: [] }) },
      ]),
    );
    renderApp("/settings", "owner");

    expect(
      await screen.findByRole("heading", { name: t("invites.empty") }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("table", { name: t("invites.table") }),
    ).not.toBeInTheDocument();
  });

  it("sends nothing when the confirmation is closed", async () => {
    const { calls } = mockApi(routes());
    renderApp("/settings", "owner");

    const table = await screen.findByRole("table", {
      name: t("invites.table"),
    });
    fireEvent.click(
      within(
        (await within(table).findByText("Dilnoza")).closest(
          "tr",
        ) as HTMLElement,
      ).getByRole("button", { name: t("invites.revoke") }),
    );
    fireEvent.click(
      within(await screen.findByRole("alertdialog")).getByRole("button", {
        name: t("common.close"),
      }),
    );

    await waitFor(() =>
      expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument(),
    );
    expect(calls.some((call) => call.method === "DELETE")).toBe(false);
  });
});
