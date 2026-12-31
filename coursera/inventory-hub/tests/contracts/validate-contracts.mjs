#!/usr/bin/env node
// Contract tests for InventoryHub. No dependencies: run with `node tests/contracts/validate-contracts.mjs`.
//
// The script checks:
//   1. every JSON example in docs/examples/ is valid against its schema in contracts/;
//   2. a set of deliberately broken payloads is rejected (negative controls prove the validator can fail);
//   3. a few static consistency rules between the client, the server and the contract stay true.
//
// Exit code 0 when every check passes, 1 otherwise.

import { readFileSync, existsSync } from 'node:fs';
import { dirname, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, '..', '..');
const contractsDir = resolve(root, 'contracts');
const examplesDir = resolve(root, 'docs', 'examples');

const schemaCache = new Map();

function loadJson(path) {
  return JSON.parse(readFileSync(path, 'utf8'));
}

function loadSchema(name, baseDir = contractsDir) {
  const path = resolve(baseDir, name);
  if (!schemaCache.has(path)) {
    schemaCache.set(path, loadJson(path));
  }
  return schemaCache.get(path);
}

function typeOf(value) {
  if (value === null) return 'null';
  if (Array.isArray(value)) return 'array';
  if (Number.isInteger(value)) return 'integer';
  return typeof value;
}

function matchesType(value, expected) {
  const actual = typeOf(value);
  if (expected === 'number') return actual === 'number' || actual === 'integer';
  return actual === expected;
}

// Minimal JSON Schema subset: type, enum, minimum, maximum, minLength, maxLength,
// properties, required, additionalProperties (boolean or schema), items, $ref (relative file).
function validate(schema, value, path, errors, baseDir) {
  if (schema.$ref) {
    const refPath = resolve(baseDir, schema.$ref);
    if (!existsSync(refPath)) {
      errors.push(`${path}: unresolved $ref "${schema.$ref}"`);
      return;
    }
    validate(loadJson(refPath), value, path, errors, dirname(refPath));
    return;
  }

  if (schema.type) {
    const types = Array.isArray(schema.type) ? schema.type : [schema.type];
    if (!types.some((expected) => matchesType(value, expected))) {
      errors.push(`${path}: expected ${types.join(' or ')}, got ${typeOf(value)}`);
      return; // further checks would be meaningless on the wrong type
    }
  }

  if (schema.enum && !schema.enum.includes(value)) {
    errors.push(`${path}: value is not one of the allowed values`);
  }

  if (typeof value === 'string') {
    if (schema.minLength !== undefined && value.length < schema.minLength) {
      errors.push(`${path}: string shorter than ${schema.minLength}`);
    }
    if (schema.maxLength !== undefined && value.length > schema.maxLength) {
      errors.push(`${path}: string longer than ${schema.maxLength}`);
    }
  }

  if (typeof value === 'number') {
    if (schema.minimum !== undefined && value < schema.minimum) {
      errors.push(`${path}: ${value} is below the minimum ${schema.minimum}`);
    }
    if (schema.maximum !== undefined && value > schema.maximum) {
      errors.push(`${path}: ${value} is above the maximum ${schema.maximum}`);
    }
  }

  if (Array.isArray(value) && schema.items) {
    value.forEach((item, index) => validate(schema.items, item, `${path}[${index}]`, errors, baseDir));
  }

  if (typeOf(value) === 'object') {
    for (const key of schema.required ?? []) {
      if (!(key in value)) {
        errors.push(`${path}: missing required property "${key}"`);
      }
    }

    const properties = schema.properties ?? {};
    for (const [key, propertyValue] of Object.entries(value)) {
      const propertyPath = `${path}.${key}`;
      if (key in properties) {
        validate(properties[key], propertyValue, propertyPath, errors, baseDir);
      } else if (schema.additionalProperties === false) {
        errors.push(`${propertyPath}: unexpected property`);
      } else if (schema.additionalProperties && typeof schema.additionalProperties === 'object') {
        validate(schema.additionalProperties, propertyValue, propertyPath, errors, baseDir);
      }
    }
  }
}

function checkAgainstSchema(schemaName, value) {
  const errors = [];
  validate(loadSchema(schemaName), value, '$', errors, contractsDir);
  return errors;
}

const results = [];

function expectValid(label, schemaName, value) {
  const errors = checkAgainstSchema(schemaName, value);
  if (errors.length === 0) {
    results.push({ ok: true, label });
  } else {
    results.push({ ok: false, label, detail: errors.join('; ') });
  }
}

function expectInvalid(label, schemaName, value, expectedFragment) {
  const errors = checkAgainstSchema(schemaName, value);
  const matched = errors.length > 0 && errors.some((error) => error.includes(expectedFragment));
  if (matched) {
    results.push({ ok: true, label: `${label} (rejected: ${errors[0]})` });
  } else if (errors.length === 0) {
    results.push({ ok: false, label, detail: 'validator accepted an invalid payload' });
  } else {
    results.push({ ok: false, label, detail: `expected an error mentioning "${expectedFragment}", got: ${errors.join('; ')}` });
  }
}

// ---------------------------------------------------------------------------
// 1. Positive checks: the documented examples satisfy the contract.
// ---------------------------------------------------------------------------
const productList = loadJson(resolve(examplesDir, 'productlist-response.json'));
const productSingle = loadJson(resolve(examplesDir, 'product-single.json'));
const productRequest = loadJson(resolve(examplesDir, 'create-product-request.json'));
const notFound = loadJson(resolve(examplesDir, 'error-product-not-found.json'));
const validationError = loadJson(resolve(examplesDir, 'validation-error.json'));

expectValid('docs/examples/productlist-response.json matches product-list.schema.json', 'product-list.schema.json', productList);
productList.forEach((product, index) => {
  expectValid(`productlist-response.json[${index}] matches product.schema.json`, 'product.schema.json', product);
});
expectValid('docs/examples/product-single.json matches product.schema.json', 'product.schema.json', productSingle);
expectValid('docs/examples/create-product-request.json matches product-request.schema.json', 'product-request.schema.json', productRequest);
expectValid('docs/examples/error-product-not-found.json matches problem.schema.json', 'problem.schema.json', notFound);
expectValid('docs/examples/validation-error.json matches problem.schema.json', 'problem.schema.json', validationError);

// The product list example must be consistent with the seeded inventory in ServerApp/Data/InventoryStore.cs.
const expectedIds = [1, 2, 3, 4, 5];
if (JSON.stringify(productList.map((p) => p.id)) === JSON.stringify(expectedIds)) {
  results.push({ ok: true, label: 'productlist-response.json lists the 5 seeded products in id order' });
} else {
  results.push({ ok: false, label: 'productlist-response.json lists the 5 seeded products in id order', detail: `ids were ${productList.map((p) => p.id).join(',')}` });
}

// ---------------------------------------------------------------------------
// 2. Negative controls: broken payloads must be rejected.
// ---------------------------------------------------------------------------
const clone = (value) => JSON.parse(JSON.stringify(value));

const missingCategory = clone(productSingle);
delete missingCategory.category;
expectInvalid('product without category is rejected', 'product.schema.json', missingCategory, 'missing required property "category"');

expectInvalid('product with negative price is rejected', 'product.schema.json', { ...clone(productSingle), price: -1 }, 'below the minimum 0');
expectInvalid('product with string stock is rejected', 'product.schema.json', { ...clone(productSingle), stock: '25' }, 'expected integer');
expectInvalid('product with fractional stock is rejected', 'product.schema.json', { ...clone(productSingle), stock: 2.5 }, 'expected integer');
expectInvalid('product with empty name is rejected', 'product.schema.json', { ...clone(productSingle), name: '' }, 'string shorter than 1');
expectInvalid('product with an extra property is rejected', 'product.schema.json', { ...clone(productSingle), sku: 'X-1' }, 'unexpected property');
expectInvalid('product with category as a plain string is rejected', 'product.schema.json', { ...clone(productSingle), category: 'Electronics' }, 'expected object');

const brokenList = clone(productList);
brokenList[2].price = -5;
expectInvalid('product list containing one invalid product is rejected', 'product-list.schema.json', brokenList, '$[2].price');
expectInvalid('product list that is not an array is rejected', 'product-list.schema.json', { products: productList }, 'expected array');

const missingName = clone(productRequest);
delete missingName.name;
expectInvalid('create request without name is rejected', 'product-request.schema.json', missingName, 'missing required property "name"');
expectInvalid('create request with negative stock is rejected', 'product-request.schema.json', { ...clone(productRequest), stock: -3 }, 'below the minimum 0');

expectInvalid('problem details with status 200 is rejected', 'problem.schema.json', { ...clone(notFound), status: 200 }, 'below the minimum 400');
expectInvalid('problem details without title is rejected', 'problem.schema.json', { status: 404 }, 'missing required property "title"');
expectInvalid('validation problem with non-string error entry is rejected', 'problem.schema.json', { ...clone(validationError), errors: { name: [42] } }, 'expected string');

// ---------------------------------------------------------------------------
// 3. Static consistency checks across the solution.
// ---------------------------------------------------------------------------
function read(relativePath) {
  return readFileSync(resolve(root, relativePath), 'utf8');
}

function expectContains(label, relativePath, needles) {
  const content = read(relativePath);
  const missing = needles.filter((needle) => !content.includes(needle));
  if (missing.length === 0) {
    results.push({ ok: true, label });
  } else {
    results.push({ ok: false, label, detail: `${relativePath} is missing: ${missing.map((n) => JSON.stringify(n)).join(', ')}` });
  }
}

expectContains('server maps GET /api/productlist', 'ServerApp/Endpoints/ProductEndpoints.cs', ['"/productlist"', '"/products/{id:int}"', 'Results.ValidationProblem', 'Results.Problem']);
expectContains('server enables CORS for the client policy', 'ServerApp/Program.cs', ['AddCors', 'UseCors(CorsPolicy)', 'AllowAnyMethod().AllowAnyHeader()', 'AddMemoryCache']);
expectContains('server caches product lists with a version-keyed key', 'ServerApp/Services/ProductService.cs', ['IMemoryCache', 'Interlocked.Increment', 'Cache:ProductsTtlSeconds']);
expectContains('client calls the same route constant', 'ClientApp/Services/ProductApiClient.cs', ['ProductListRoute = "api/productlist"', 'DistinctBy', 'SemaphoreSlim', '_inFlight', 'JsonException', 'HttpRequestException', 'OperationCanceledException']);
expectContains('client model declares the contract JSON names', 'ClientApp/Models/Product.cs', ['[JsonPropertyName("id")]', '[JsonPropertyName("name")]', '[JsonPropertyName("price")]', '[JsonPropertyName("stock")]', '[JsonPropertyName("category")]']);
expectContains('client category model declares the contract JSON names', 'ClientApp/Models/Category.cs', ['[JsonPropertyName("id")]', '[JsonPropertyName("name")]']);
expectContains('products page handles loading, error and empty states', 'ClientApp/Pages/FetchProducts.razor', ['@page "/products"', '@page "/fetchproducts"', 'state-loading', 'state-error', 'state-empty', 'Try again', '@key="product.Id"']);
expectContains('reflection document exists and mentions Copilot', 'REFLECTION.md', ['Copilot']);

// ---------------------------------------------------------------------------
// Report
// ---------------------------------------------------------------------------
let failures = 0;
for (const result of results) {
  if (result.ok) {
    console.log(`PASS  ${result.label}`);
  } else {
    failures++;
    console.log(`FAIL  ${result.label}\n      ${result.detail}`);
  }
}

console.log('');
console.log(`contract tests: ${results.length - failures} passed, ${failures} failed (${relative(process.cwd(), here) || 'tests/contracts'})`);
process.exit(failures === 0 ? 0 : 1);
