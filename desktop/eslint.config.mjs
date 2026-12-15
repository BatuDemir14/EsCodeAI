import js from '@eslint/js';
import globals from 'globals';
import tseslint from 'typescript-eslint';
import reactHooks from 'eslint-plugin-react-hooks';
import jsxA11y from 'eslint-plugin-jsx-a11y';
import prettier from 'eslint-config-prettier';

export default tseslint.config(
  { ignores: ['dist', 'node_modules', 'electron', 'coverage'] },
  {
    files: ['src/**/*.{ts,tsx}'],
    extends: [js.configs.recommended, ...tseslint.configs.recommended, jsxA11y.flatConfigs.recommended, prettier],
    languageOptions: {
      ecmaVersion: 2022,
      globals: { ...globals.browser }
    },
    plugins: { 'react-hooks': reactHooks },
    rules: {
      ...reactHooks.configs.recommended.rules,
      '@typescript-eslint/no-explicit-any': 'error',
      '@typescript-eslint/no-unused-vars': ['error', { argsIgnorePattern: '^_', varsIgnorePattern: '^_' }],
      // The IDE intentionally focuses inline rename / quick-open / inline-edit inputs when they appear
      // (same behaviour as VS Code); removing autoFocus would change behaviour.
      'jsx-a11y/no-autofocus': 'off',
      // An effect may only return a clean-up function. A concise arrow body returns whatever the call returns:
      // Chromium's scrollIntoView() now returns a Promise, which crashed the whole window ("destroy is not a function").
      'no-restricted-syntax': [
        'error',
        {
          selector:
            'CallExpression[callee.name=/^(useEffect|useLayoutEffect)$/] > ArrowFunctionExpression[expression=true]',
          message: 'Give the effect a block body ({ ... }); an effect may only return a clean-up function.'
        }
      ]
    }
  },
  {
    files: ['src/**/*.test.{ts,tsx}', 'src/test/**/*.{ts,tsx}'],
    languageOptions: { globals: { ...globals.browser, ...globals.node } }
  }
);
