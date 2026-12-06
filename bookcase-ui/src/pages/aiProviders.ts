import type { components } from '../api/schema';

type AiProvider = components['schemas']['AIProvider'];

const labels: Record<AiProvider, string> = {
  Anthropic: 'Anthropic (Claude)',
  MicrosoftFoundry: 'Microsoft Foundry (Claude)',
  AzureOpenAI: 'Azure OpenAI (GPT-4o)',
};

// The provider picker's items, labelled as the classic pages label them.
export function providerItems(providers: AiProvider[]): { title: string; value: AiProvider }[] {
  return providers.map((value) => ({ title: labels[value], value }));
}
