// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// @ts-check
import stylistic from '@stylistic/eslint-plugin';
import { defineConfig } from 'eslint/config';
import components from '../eslint.config.mjs';

export default defineConfig(components, {
  files: ['src/**/*.ts'],
  plugins: {
    '@stylistic': stylistic,
  },
  languageOptions: {
    globals: {
      DotNet: 'readonly',
    },
  },
  rules: {
    // Formatting rules for the product code. The tests only use the shared rules from ../eslint.config.mjs.
    '@stylistic/indent': ['error', 2],
    '@stylistic/quotes': ['error', 'single', { 'avoidEscape': true }],
    '@stylistic/semi': ['error', 'always'],
    '@stylistic/semi-style': ['error', 'last'],
    '@stylistic/semi-spacing': ['error', { 'after': true }],
    '@stylistic/spaced-comment': ['error', 'always'],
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
    '@stylistic/dot-location': ['error', 'property'],
    '@stylistic/no-multi-spaces': ['error'],
    '@stylistic/list-style': ['error'],
    '@stylistic/block-spacing': ['error'],
    '@stylistic/function-call-spacing': ['error', 'never'],
    '@stylistic/key-spacing': ['error', { 'mode': 'strict' }],
    '@stylistic/keyword-spacing': ['error', { 'before': true }],
    '@stylistic/lines-between-class-members': ['error', 'always'],
    '@stylistic/new-parens': ['error'],
    '@stylistic/no-multiple-empty-lines': ['error'],
    '@stylistic/no-whitespace-before-property': ['error'],
    '@stylistic/space-before-function-paren': ['error', {
      'anonymous': 'never',
      'named': 'never',
      'asyncArrow': 'always',
    }],
    '@stylistic/space-in-parens': ['error', 'never'],
    '@stylistic/space-infix-ops': ['error'],
  },
});
