module.exports = {
  root: true,
  extends: ["react-app", "react-app/jest", "plugin:jsx-a11y/recommended", "prettier"],
  rules: {
    "no-console": "error",
    "@typescript-eslint/no-explicit-any": "warn",
    "react-hooks/rules-of-hooks": "error",
    "react-hooks/exhaustive-deps": "warn"
  }
};
