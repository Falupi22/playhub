import { Center, Loader } from "@mantine/core";
import { Navigate, Outlet, useLocation } from "react-router";
import { useMe } from "../api/queries";
import { NotFoundPage } from "../pages/NotFoundPage";

export function RequireAuth({ admin = false }: { admin?: boolean }) {
  const { data: me, isLoading } = useMe();
  const location = useLocation();

  if (isLoading) {
    return (
      <Center py="xl">
        <Loader aria-label="Loading" />
      </Center>
    );
  }
  if (!me) return <Navigate to={`/login?returnUrl=${encodeURIComponent(location.pathname + location.search)}`} replace />;
  if (admin && me.role !== "Admin") return <NotFoundPage />;
  return <Outlet />;
}
