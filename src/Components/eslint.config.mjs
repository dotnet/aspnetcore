// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Shared ESLint configuration for the TypeScript in the Components npm workspaces. It only contains rules that
// catch likely bugs; formatting rules are added by individual projects (see Web.JS/eslint.config.mjs).

// @ts-check
import eslint from '@eslint/js';
import { defineConfig } from 'eslint/config';
import tseslint from 'typescript-eslint';

export default defineConfig({
  ignores: ['**/dist/'],
}, {
  files: ['**/*.ts'],
  extends: [
    eslint.configs.recommended,
    tseslint.configs.recommended,
  ],
  rules: {
    '@typescript-eslint/no-use-before-define': ['off'],
    '@typescript-eslint/no-explicit-any': 'warn',
    '@typescript-eslint/no-unused-vars': ['error', { 'varsIgnorePattern': '^_', 'argsIgnorePattern': '^_', 'caughtErrors': 'none' }],
    'no-var': 'error',
    'prefer-const': 'error',
    'unicode-bom': ['error', 'never'],
    'curly': ['error'],
    'eqeqeq': ['error', 'always'],
    'no-eq-null': ['error'],
    'no-unused-labels': ['error'],
    'require-await': ['error'],
    'no-multi-assign': ['error'],
    'no-unneeded-ternary': ['error'],
    'one-var': ['error', 'never'],
  },
});
