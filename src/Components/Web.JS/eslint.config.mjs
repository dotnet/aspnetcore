// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// @ts-check
import eslint from '@eslint/js';
import stylistic from '@stylistic/eslint-plugin';
import { defineConfig } from 'eslint/config';
import tseslint from 'typescript-eslint';

export default defineConfig({
  files: ['src/**/*.ts'],
  extends: [
    eslint.configs.recommended,
    tseslint.configs.recommended,
  ],
  plugins: {
    '@stylistic': stylistic,
  },
  languageOptions: {
    globals: {
      DotNet: 'readonly',
    },
  },
  rules: {
    // Place to specify ESLint rules. Can be used to overwrite rules specified from the extended configs
    // e.g. '@typescript-eslint/explicit-function-return-type': 'off',
    '@stylistic/indent': ['error', 2],
    '@typescript-eslint/no-use-before-define': ['off'],
    '@typescript-eslint/no-explicit-any': 'warn',
    '@typescript-eslint/no-unused-vars': ['error', { 'varsIgnorePattern': '^_', 'argsIgnorePattern': '^_', 'caughtErrors': 'none' }],
    'no-var': 'error',
    'prefer-const': 'error',
    '@stylistic/quotes': ['error', 'single', { 'avoidEscape': true }],
    '@stylistic/semi': ['error', 'always'],
    '@stylistic/semi-style': ['error', 'last'],
    '@stylistic/semi-spacing': ['error', { 'after': true }],
    '@stylistic/spaced-comment': ['error', 'always'],
    'unicode-bom': ['error', 'never'],
    '@stylistic/brace-style': ['error', '1tbs'],
    '@stylistic/comma-dangle': [
      'error', {
        'arrays': 'always-multiline',
        'objects': 'always-multiline',
        'imports': 'always-multiline',
        'exports': 'always-multiline',
        'functions': 'ignore',
        'enums': 'always-multiline',
        'tuples': 'always-multiline',
        'generics': 'ignore',
      }],
    '@stylistic/comma-style': ['error', 'last'],
    '@stylistic/comma-spacing': ['error', { 'after': true }],
    '@stylistic/no-trailing-spaces': ['error'],
    'curly': ['error'],
    '@stylistic/dot-location': ['error', 'property'],
    'eqeqeq': ['error', 'always'],
    'no-eq-null': ['error'],
    '@stylistic/no-multi-spaces': ['error'],
    'no-unused-labels': ['error'],
    'require-await': ['error'],
    '@stylistic/array-bracket-newline': ['error', { 'multiline': true, 'minItems': 4 }],
    '@stylistic/array-bracket-spacing': ['error', 'never'],
    '@stylistic/array-element-newline': ['error', { 'minItems': 3 }],
    '@stylistic/block-spacing': ['error'],
    '@stylistic/function-call-spacing': ['error', 'never'],
    '@stylistic/function-paren-newline': ['error', 'multiline'],
    '@stylistic/key-spacing': ['error', { 'mode': 'strict' }],
    '@stylistic/keyword-spacing': ['error', { 'before': true }],
    '@stylistic/lines-between-class-members': ['error', 'always'],
    '@stylistic/new-parens': ['error'],
    'no-multi-assign': ['error'],
    '@stylistic/no-multiple-empty-lines': ['error'],
    'no-unneeded-ternary': ['error'],
    '@stylistic/no-whitespace-before-property': ['error'],
    'one-var': ['error', 'never'],
    '@stylistic/space-before-function-paren': ['error', {
      'anonymous': 'never',
      'named': 'never',
      'asyncArrow': 'always',
    }],
    '@stylistic/space-in-parens': ['error', 'never'],
    '@stylistic/space-infix-ops': ['error'],
  },
});
