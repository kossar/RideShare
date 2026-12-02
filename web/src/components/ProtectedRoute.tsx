import { useContext } from "react";
import { Navigate, useLocation } from "react-router-dom";
import { AppContext } from "../context/AppContext";

interface IProtectedRouteProps {
  children: React.ReactElement;
}

const ProtectedRoute = ({ children }: IProtectedRouteProps) => {
  const { auth } = useContext(AppContext);
  const location = useLocation();

  if (!auth.token) {
    return <Navigate to="/identity/login" state={{ from: location }} replace />;
  }

  return children;
};

export default ProtectedRoute;
