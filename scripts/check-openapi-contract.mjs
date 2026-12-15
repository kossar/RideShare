#!/usr/bin/env node
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";

const HTTP_METHODS = new Set([
  "get",
  "put",
  "post",
  "delete",
  "options",
  "head",
  "patch",
  "trace",
]);

const PROBLEM_SCHEMAS = new Set([
  "#/components/schemas/Microsoft.AspNetCore.Mvc.ProblemDetails",
  "#/components/schemas/Microsoft.AspNetCore.Mvc.ValidationProblemDetails",
]);

function parseArgs(argv) {
  const args = {
    specPath: "contracts/openapi.json",
    basePath: null,
    baseRef: null,
  };

  for (let i = 0; i < argv.length; i++) {
    const token = argv[i];
    if (token === "--spec" && i + 1 < argv.length) {
      args.specPath = argv[++i];
    } else if (token === "--base" && i + 1 < argv.length) {
      args.basePath = argv[++i];
    } else if (token === "--base-ref" && i + 1 < argv.length) {
      args.baseRef = argv[++i];
    } else {
      throw new Error(`Unknown or incomplete argument: ${token}`);
    }
  }

  return args;
}

function loadSpecFromGit(ref, repoRelativePath) {
  try {
    const raw = execFileSync("git", ["show", `${ref}:${repoRelativePath}`], {
      encoding: "utf8",
      stdio: ["ignore", "pipe", "pipe"],
    });
    return JSON.parse(raw);
  } catch {
    return null;
  }
}

function resolveSchema(spec, schemaOrRef) {
  if (!schemaOrRef || typeof schemaOrRef !== "object") {
    return null;
  }
  if (schemaOrRef.$ref) {
    const prefix = "#/components/schemas/";
    if (!schemaOrRef.$ref.startsWith(prefix)) {
      return null;
    }
    const name = schemaOrRef.$ref.slice(prefix.length);
    return spec.components?.schemas?.[name] ?? null;
  }
  return schemaOrRef;
}

const COMPONENT_KEY_REGEX = /^[a-zA-Z0-9.\-_]+$/;

const ANONYMOUS_OPERATIONS = new Set([
  "POST /api/v1/Account/Login",
  "POST /api/v1/Account/Register",
  "POST /api/v1/Account/Refresh",
  "POST /api/v1/Account/Logout",
  "POST /api/v1/Account/ForgotPassword",
  "POST /api/v1/Account/ResetPassword",
  "POST /api/v1/Account/ConfirmEmail",
  "GET /api/v1/App/config",
  "GET /api/v1/Faq",
  "GET /api/v1/Locations/geocode",
  "GET /api/v1/Reviews/user/{userId}",
  "GET /api/v1/TransportNeeds",
  "GET /api/v1/TransportNeeds/{id}",
  "GET /api/v1/TransportOffers",
  "GET /api/v1/TransportOffers/{id}",
  "GET /api/v1/Transports/Latest",
  "GET /api/v1/TripShares/{token}",
  "GET /api/v1/Users/{id}/public-profile",
]);

function normalizeLegacySchemaKey(schemaName) {
  const genericMatch = schemaName.match(/^([^`]+)`\d+\[\[([^\]]+)\]\]$/);
  if (!genericMatch) {
    return schemaName;
  }
  const baseName = genericMatch[1];
  const argFullType = genericMatch[2].split(",")[0].trim();
  const argShortName = argFullType.split(".").pop();
  return `${baseName}_${argShortName}`;
}

function validateHardeningInvariants(spec) {
  const errors = [];

  if (!spec || typeof spec !== "object") {
    return ["OpenAPI spec is not a JSON object."];
  }
  if (typeof spec.openapi !== "string" || !spec.openapi.startsWith("3.0.")) {
    errors.push(`Expected OpenAPI 3.0.x version, got '${spec.openapi}'.`);
  }
  if (!spec.paths || Object.keys(spec.paths).length === 0) {
    errors.push("OpenAPI spec contains no paths.");
  }

  if (Array.isArray(spec.security) && spec.security.length > 0) {
    errors.push("Top-level global 'security' must not be set when [AllowAnonymous] routes exist.");
  }

  const bearer = spec.components?.securitySchemes?.Bearer;
  if (!bearer || bearer.type !== "http" || bearer.scheme !== "bearer" || bearer.bearerFormat !== "JWT") {
    errors.push("components.securitySchemes.Bearer must use type 'http', scheme 'bearer', and bearerFormat 'JWT'.");
  }

  const seenOperationIds = new Map();

  for (const [routePath, pathItem] of Object.entries(spec.paths ?? {})) {
    for (const [method, operation] of Object.entries(pathItem ?? {})) {
      if (!HTTP_METHODS.has(method.toLowerCase())) {
        continue;
      }

      const label = `${method.toUpperCase()} ${routePath}`;
      const opId = operation?.operationId;
      if (typeof opId !== "string" || !/^[A-Za-z][A-Za-z0-9_]*$/.test(opId)) {
        errors.push(`${label}: missing or invalid operationId '${opId ?? ""}'.`);
      } else if (seenOperationIds.has(opId)) {
        errors.push(
          `${label}: duplicate operationId '${opId}' (already used by ${seenOperationIds.get(opId)}).`
        );
      } else {
        seenOperationIds.set(opId, label);
      }

      if (!Array.isArray(operation?.tags) || operation.tags.length === 0) {
        errors.push(`${label}: missing OpenAPI tags.`);
      }
      if (typeof operation?.summary !== "string" || operation.summary.trim().length === 0) {
        errors.push(`${label}: missing OpenAPI summary.`);
      }

      if (ANONYMOUS_OPERATIONS.has(label)) {
        if (Array.isArray(operation?.security) && operation.security.length > 0) {
          errors.push(`${label}: anonymous operation must not declare Bearer security.`);
        }
      } else {
        const hasBearer =
          Array.isArray(operation?.security) &&
          operation.security.some((req) => Object.prototype.hasOwnProperty.call(req, "Bearer"));
        if (!hasBearer) {
          errors.push(`${label}: authenticated operation must declare Bearer security.`);
        }
      }

      for (const [statusCode, response] of Object.entries(operation?.responses ?? {})) {
        if (!statusCode.startsWith("4") && !statusCode.startsWith("5")) {
          continue;
        }

        const content = response?.content;
        if (!content || !content["application/problem+json"]) {
          errors.push(
            `${label} (${statusCode}): error response must declare 'application/problem+json'.`
          );
          continue;
        }

        const mediaKeys = Object.keys(content);
        if (mediaKeys.length !== 1 || mediaKeys[0] !== "application/problem+json") {
          errors.push(
            `${label} (${statusCode}): expected only 'application/problem+json', got [${mediaKeys.join(", ")}].`
          );
        }

        const schemaRef = content["application/problem+json"]?.schema?.$ref;
        if (!PROBLEM_SCHEMAS.has(schemaRef)) {
          errors.push(
            `${label} (${statusCode}): error schema must reference ProblemDetails or ValidationProblemDetails, got '${schemaRef ?? "inline"}'.`
          );
        }
      }
    }
  }

  const schemas = spec.components?.schemas ?? {};
  for (const [schemaName, schema] of Object.entries(schemas)) {
    if (!COMPONENT_KEY_REGEX.test(schemaName)) {
      errors.push(
        `Schema key '${schemaName}' violates OpenAPI 3.0 component key pattern ^[a-zA-Z0-9.\\-_]+$.`
      );
    }
    if (Array.isArray(schema?.enum) && schema.type !== "string") {
      errors.push(`Schema '${schemaName}' uses non-string enum type '${schema.type}'.`);
    }
    for (const [propName, propSchema] of Object.entries(schema?.properties ?? {})) {
      if (Array.isArray(propSchema?.enum) && propSchema.type !== "string") {
        errors.push(
          `Property '${schemaName}.${propName}' uses non-string enum type '${propSchema.type}'.`
        );
      }
    }
  }

  const nonNullableChecks = [
    ["RideShare.Application.DTOs.Identity.JwtResponse", "token"],
    ["RideShare.Application.DTOs.Identity.JwtResponse", "refreshToken"],
    ["RideShare.Application.DTOs.Device.RegisterDeviceRequest", "platform"],
    ["RideShare.Application.DTOs.Device.RegisterDeviceRequest", "pushToken"],
    ["RideShare.Application.DTOs.Device.UserDeviceModel", "platform"],
    ["RideShare.Application.DTOs.Notification.NotificationModel", "type"],
    ["RideShare.Application.DTOs.Identity.AccountDataExportModel", "profile"],
    ["RideShare.Application.DTOs.Identity.AccountDataExportModel", "ads"],
  ];

  for (const [schemaName, propName] of nonNullableChecks) {
    const prop = schemas[schemaName]?.properties?.[propName];
    if (!prop) {
      errors.push(`Expected schema property '${schemaName}.${propName}' is missing.`);
    } else if (prop.nullable === true) {
      errors.push(`Non-nullable property '${schemaName}.${propName}' must not set nullable: true.`);
    }
  }

  const nullableChecks = [
    ["RideShare.Application.DTOs.Device.RegisterDeviceRequest", "deviceName"],
    ["RideShare.Application.DTOs.Device.UserDeviceModel", "deviceName"],
    ["RideShare.Application.DTOs.Identity.LogoutRequest", "refreshToken"],
    ["RideShare.Application.DTOs.Notification.NotificationModel", "linkUrl"],
    ["RideShare.Application.DTOs.Transport.TransportMatchModel", "vehicle"],
    ["RideShare.Application.DTOs.Transport.TransportMatchModel", "submitter"],
    ["RideShare.Application.DTOs.Transport.OfferForNeedRequest", "vehicle"],
    ["RideShare.Application.DTOs.TransportNeed.TransportNeedModel", "poster"],
    ["RideShare.Application.DTOs.TransportOffer.TransportOfferModel", "poster"],
  ];

  for (const [schemaName, propName] of nullableChecks) {
    const prop = schemas[schemaName]?.properties?.[propName];
    if (!prop) {
      errors.push(`Expected schema property '${schemaName}.${propName}' is missing.`);
    } else if (prop.nullable !== true) {
      errors.push(`Nullable property '${schemaName}.${propName}' must set nullable: true.`);
    }
  }

  const enumChecks = [
    ["RideShare.Application.DTOs.Device.RegisterDeviceRequest", "platform", ["iOS", "Android", "Web"]],
    ["RideShare.Application.DTOs.Device.UserDeviceModel", "platform", ["iOS", "Android", "Web"]],
    ["RideShare.Application.DTOs.Alert.CreateSavedAlertRequest", "adType", ["Any", "Need", "Offer"]],
    ["RideShare.Application.DTOs.Transport.TransportMatchModel", "status", ["Submitted", "Accepted", "Denied", "Completed", "Cancelled"]],
    ["RideShare.Application.DTOs.Moderation.ReportModel", "status", ["Open", "Resolved", "Dismissed"]],
    ["RideShare.Application.DTOs.Moderation.ResolveReportRequest", "status", ["Resolved", "Dismissed"]],
    ["RideShare.Application.DTOs.TransportNeed.CreateUpdateTransportNeedModel", "luggageSize", ["None", "Small", "Medium", "Large"]],
  ];

  for (const [schemaName, propName, expectedValues] of enumChecks) {
    const prop = schemas[schemaName]?.properties?.[propName];
    if (!prop) {
      errors.push(`Expected enum property '${schemaName}.${propName}' is missing.`);
      continue;
    }
    if (prop.type !== "string" || !Array.isArray(prop.enum)) {
      errors.push(`Property '${schemaName}.${propName}' must declare string enum values.`);
      continue;
    }
    for (const val of expectedValues) {
      if (!prop.enum.includes(val)) {
        errors.push(`Property '${schemaName}.${propName}' enum is missing value '${val}'.`);
      }
    }
  }

  return errors;
}

function isHardenedSpec(spec) {
  const paths = Object.values(spec?.paths ?? {});
  for (const pathItem of paths) {
    for (const [method, op] of Object.entries(pathItem ?? {})) {
      if (HTTP_METHODS.has(method.toLowerCase()) && !op?.operationId) {
        return false;
      }
    }
  }

  const jwtSchema = spec?.components?.schemas?.["RideShare.Application.DTOs.Identity.JwtResponse"];
  const jwtRequired = Array.isArray(jwtSchema?.required) ? jwtSchema.required : [];
  if (!jwtRequired.includes("token") || !jwtRequired.includes("firstName")) {
    return false;
  }

  return paths.length > 0;
}

function checkBreakingRegressions(baseSpec, currentSpec) {
  const errors = [];

  for (const [routePath, basePathItem] of Object.entries(baseSpec.paths ?? {})) {
    const curPathItem = currentSpec.paths?.[routePath];
    if (!curPathItem) {
      errors.push(`Breaking change: removed path '${routePath}'.`);
      continue;
    }

    for (const [method, baseOp] of Object.entries(basePathItem ?? {})) {
      if (!HTTP_METHODS.has(method.toLowerCase())) {
        continue;
      }
      const label = `${method.toUpperCase()} ${routePath}`;
      const curOp = curPathItem[method];
      if (!curOp) {
        errors.push(`Breaking change: removed operation ${label}.`);
        continue;
      }

      if (baseOp.operationId && curOp.operationId !== baseOp.operationId) {
        errors.push(
          `Breaking change: ${label} operationId changed from '${baseOp.operationId}' to '${curOp.operationId}'.`
        );
      }

      for (const statusCode of Object.keys(baseOp.responses ?? {})) {
        if (statusCode.startsWith("2") && !curOp.responses?.[statusCode]) {
          errors.push(`Breaking change: ${label} removed success response ${statusCode}.`);
        }
      }
    }
  }

  const baseSchemas = baseSpec.components?.schemas ?? {};
  const curSchemas = currentSpec.components?.schemas ?? {};

  for (const [schemaName, baseSchema] of Object.entries(baseSchemas)) {
    const normalizedName = normalizeLegacySchemaKey(schemaName);
    const curSchema = curSchemas[schemaName] ?? curSchemas[normalizedName];
    if (!curSchema) {
      errors.push(`Breaking change: removed component schema '${schemaName}'.`);
      continue;
    }

    const baseReq = new Set(baseSchema.required ?? []);
    for (const reqProp of curSchema.required ?? []) {
      if (!baseReq.has(reqProp)) {
        errors.push(
          `Breaking change: schema '${schemaName}' added new required property '${reqProp}'.`
        );
      }
    }

    for (const [propName, baseProp] of Object.entries(baseSchema.properties ?? {})) {
      const curProp = curSchema.properties?.[propName];
      if (!curProp) {
        errors.push(`Breaking change: removed property '${schemaName}.${propName}'.`);
        continue;
      }

      const resolvedBase = resolveSchema(baseSpec, baseProp);
      const resolvedCur = resolveSchema(currentSpec, curProp);
      if (resolvedBase?.type && resolvedCur?.type && resolvedBase.type !== resolvedCur.type) {
        errors.push(
          `Breaking change: '${schemaName}.${propName}' type changed from '${resolvedBase.type}' to '${resolvedCur.type}'.`
        );
      }

      if (Array.isArray(baseProp.enum) && Array.isArray(curProp.enum)) {
        for (const enumVal of baseProp.enum) {
          if (!curProp.enum.includes(enumVal)) {
            errors.push(
              `Breaking change: '${schemaName}.${propName}' removed enum value '${enumVal}'.`
            );
          }
        }
      }
    }
  }

  return errors;
}

function main() {
  const args = parseArgs(process.argv.slice(2));
  const resolvedSpecPath = path.resolve(args.specPath);
  const currentSpec = JSON.parse(fs.readFileSync(resolvedSpecPath, "utf8"));

  const invariantErrors = validateHardeningInvariants(currentSpec);
  if (invariantErrors.length > 0) {
    console.error("OpenAPI contract validation failed:");
    for (const err of invariantErrors) {
      console.error(`  - ${err}`);
    }
    process.exit(1);
  }

  let baseSpec = null;
  if (args.basePath) {
    baseSpec = JSON.parse(fs.readFileSync(path.resolve(args.basePath), "utf8"));
  } else if (args.baseRef) {
    baseSpec = loadSpecFromGit(args.baseRef, args.specPath);
  }

  if (baseSpec) {
    if (!isHardenedSpec(baseSpec)) {
      console.log(
        "Base branch OpenAPI spec predates contract hardening (missing operationIds or non-nullable required/camelCase baseline); skipping base regression diff."
      );
    } else {
      const regressionErrors = checkBreakingRegressions(baseSpec, currentSpec);
      if (regressionErrors.length > 0) {
        console.error("Breaking OpenAPI schema regressions detected:");
        for (const err of regressionErrors) {
          console.error(`  - ${err}`);
        }
        process.exit(1);
      }
      console.log("No breaking OpenAPI schema regressions against base contract.");
    }
  }

  console.log("OpenAPI contract checks passed.");
}

main();
