import { describe, expect, it } from 'vitest';
import { providerItems } from './aiProviders';

describe('providerItems', () => {
  it('labels each provider as the classic pages do, keeping the value', () => {
    expect(providerItems(['Anthropic', 'MicrosoftFoundry', 'AzureOpenAI'])).toEqual([
      { title: 'Anthropic (Claude)', value: 'Anthropic' },
      { title: 'Microsoft Foundry (Claude)', value: 'MicrosoftFoundry' },
      { title: 'Azure OpenAI (GPT-4o)', value: 'AzureOpenAI' },
    ]);
  });

  it('gives no items for no providers', () => {
    expect(providerItems([])).toEqual([]);
  });
});
