using Microsoft.Xrm.Sdk;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;

namespace MSB365{
    public class P360Automation : PluginBase{
        private static readonly HttpClient HttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        private const string SfTokenUrl = "https://orgfarm-3202bd8163-dev-ed.develop.my.salesforce.com/services/oauth2/token";
        private const string SfClientId = "3MVG9dAEux2v1sLuGMDqrR4bbc_.NAkMJa564u0A9s.rPgkntGTH8L0s6RsoHQ1qEO.HzOwCzh4ahI.eZG9Ir";
        private const string SfClientSecret = "4103FF4F20FCF13AF60370F9A1A507AC6B9AED0306E2F987FA20316E5990E646";
        private const string SfCreateAccountUrl = "https://orgfarm-3202bd8163-dev-ed.develop.my.salesforce.com/services/data/v60.0/sobjects/Account/";

        private const string DummyAddToJiraField = "new_add_to_jira";
        private const string DummyAddToJiraInternalField = "new_dummy_add_to_jira_internal";
        private const string DummyRecordTypeField = "new_recordtypeid";
        private const string DummyTargetRecordTypeValue = "100000004";
        private const string PreImageAlias = "PreImage";

        private const string JiraBaseUrl = "https://publicissapient-dojo-step.atlassian.net";
        private const string JiraCreateIssueUrl = "https://publicissapient-dojo-step.atlassian.net/rest/api/3/issue";
        private const string JiraProjectKey = "CRMI";
        private const string JiraUserEmail = "shubham.singhal@publicisresources.com";
        private const string JiraApiToken = "ATATT3xFfGF0wfBz8g-wywB3AJVXOiiRPpaFuVc4xInSpxbBr9bIJAV3jC2b7PDCeT-Fa2qdqe44rDTPyHLpLshAYkE4_cZhJhnUFUhqS6kDCG0IaWMQBWmKf32M67bUdBvvwxLEgj539chyEyCR1D0ox-szbWvZ8RcdpPCqoamkKB1qFkt3cYQ=C2422951";
        private const string JiraIssueTypeName = "Story";
        public P360Automation(string unsecureConfiguration, string secureConfiguration): base(typeof(P360Automation)){

        }
        protected override void ExecuteDataversePlugin(ILocalPluginContext localPluginContext){
            if(localPluginContext == null){
                throw new ArgumentNullException(nameof(localPluginContext));
            }
            var context = localPluginContext.PluginExecutionContext;
            try{
                if(context.PrimaryEntityName != "incident"){
                    return;
                }
                if(context.MessageName != "Create" && context.MessageName != "Update"){
                    return;
                }
                if(!context.InputParameters.Contains("Target") || !(context.InputParameters["Target"] is Entity target))
                {
                    return;
                }
                if (context.Stage == 20){
                   // target["title"] = "Updated by TestDev Plugin";
                    return;
                }
                if(context.Stage == 40 && context.MessageName == "Update"){
                    localPluginContext.Trace("PostOperation step reached for API call.");
                    Entity preImage = null;
                    string keys = context.PreEntityImages != null ? string.Join(",", context.PreEntityImages.Keys) : "<null>";
                    if(context.PreEntityImages != null && context.PreEntityImages.Contains(PreImageAlias)){
                        preImage = context.PreEntityImages[PreImageAlias];
                    }

                    bool shouldTriggerJira = ShouldTriggerJiraSync(localPluginContext,context.MessageName, target, preImage);
                    localPluginContext.Trace($"Jira condition evaluated for incident {target.Id} ({context.MessageName}): shouldTrigger={shouldTriggerJira}");

                   /* if(!shouldTriggerJira){
                        return;
                    } */
                    CreateJiraTicket(localPluginContext, target, preImage);
                  //  CreateSalesforceAccount(localPluginContext, target);
                    // Step 3 will add the HTTP / API call here
                }
            }
            catch (Exception ex){
                throw new InvalidPluginExecutionException($"An error occurred in Plugin1: {ex.Message}", ex);
            }
        }

        private static bool ShouldTriggerJiraSync(ILocalPluginContext localPluginContext,string messageName, Entity target, Entity preImage){
            string recordTypeValue = GetEffectiveString(target, preImage, DummyRecordTypeField);
            if(!string.Equals(recordTypeValue, DummyTargetRecordTypeValue, StringComparison.OrdinalIgnoreCase)){
                return false;
            }

            bool currentAddToJira = GetEffectiveBool(target, preImage, DummyAddToJiraField);
            bool currentAddToJiraInternal = GetEffectiveBool(target, preImage, DummyAddToJiraInternalField);
            localPluginContext.Trace($"80@@@@@@ recordTypeValue '{currentAddToJira}'");
            if(messageName == "Create"){
                return currentAddToJira || currentAddToJiraInternal;
            }

            if(messageName == "Update"){
                bool previousAddToJira = GetBoolAttribute(preImage, DummyAddToJiraField);
                bool previousAddToJiraInternal = GetBoolAttribute(preImage, DummyAddToJiraInternalField);

                bool addToJiraMatched = currentAddToJira && (previousAddToJira != currentAddToJira);
                bool addToJiraInternalMatched = currentAddToJiraInternal && (previousAddToJiraInternal != currentAddToJiraInternal);

                return addToJiraMatched || addToJiraInternalMatched;
            }

            return false;
        }

        private static bool GetEffectiveBool(Entity target, Entity preImage, string attributeName){
            if(target != null && target.Contains(attributeName) && target[attributeName] is bool targetBool){
                return targetBool;
            }
            return GetBoolAttribute(preImage, attributeName);
        }

        private static bool GetBoolAttribute(Entity entity, string attributeName){
            if(entity != null && entity.Contains(attributeName) && entity[attributeName] is bool val){
                return val;
            }
            return false;
        }

        private static string GetEffectiveString(Entity target, Entity preImage, string attributeName){
            if(target != null && target.Contains(attributeName) && target[attributeName] != null){
                if(target[attributeName] is OptionSetValue targetOsv){
                    return targetOsv.Value.ToString();
                }
                return target[attributeName].ToString();
            }
            if(preImage != null && preImage.Contains(attributeName) && preImage[attributeName] != null){
                if(preImage[attributeName] is OptionSetValue preImageOsv){
                    return preImageOsv.Value.ToString();
                }
            return preImage[attributeName].ToString();
            }
            return string.Empty;
        }

        private void CreateJiraTicket(ILocalPluginContext localPluginContext, Entity target, Entity preImage){
            if(string.IsNullOrWhiteSpace(JiraCreateIssueUrl) || string.IsNullOrWhiteSpace(JiraProjectKey) || string.IsNullOrWhiteSpace(JiraUserEmail) || string.IsNullOrWhiteSpace(JiraApiToken)){
                throw new InvalidPluginExecutionException("Jira configuration constants are not fully set.");
            }
            string subject = GetEffectiveString(target, preImage, "title");
            string caseNumber = GetEffectiveString(target, preImage, "ticketnumber");
            string description = GetEffectiveString(target, preImage, "description");
            string summaryText = (!string.IsNullOrWhiteSpace(subject) && !string.IsNullOrWhiteSpace(caseNumber)) ? $"{subject} : Case {caseNumber}" : (!string.IsNullOrWhiteSpace(subject) ? subject : $"Case {target.Id}");
            string summary = EscapeJsonString(summaryText);
            string descriptionText = EscapeJsonString(!string.IsNullOrWhiteSpace(description) ? description : $"Created from Dynamics 365 Case (incident) ID: {target.Id}");
            string projectKey = EscapeJsonString(JiraProjectKey);
            string issueType = EscapeJsonString(JiraIssueTypeName);
            string label = EscapeJsonString("PMS_Backlog");
            // Jira REST API v3 uses Atlassian Document Format (ADF) for description
            string issueJson = $@"{{
                ""fields"": {{
                ""project"": {{ ""key"": ""{projectKey}"" }},
                ""summary"": ""{summary}"",
                ""issuetype"": {{ ""name"": ""{issueType}"" }},
                ""labels"": [ ""{label}"" ],
                ""description"": {{
                ""type"": ""doc"",
                ""version"": 1,
                ""content"": [
                {{
                ""type"": ""paragraph"",
                ""content"": [
                {{
                ""type"": ""text"",
                ""text"": ""{descriptionText}""
                }}
                ]
                }}
                ]
                }}
                }}
            }}";
            string basicAuthValue = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{JiraUserEmail}:{JiraApiToken}"));
            localPluginContext.Trace($"Jira request payload:174@@@@ {issueJson}");

    using (var request = new HttpRequestMessage(HttpMethod.Post, JiraCreateIssueUrl))
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basicAuthValue);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new StringContent(issueJson, Encoding.UTF8, "application/json");

        var response = HttpClient.SendAsync(request).GetAwaiter().GetResult();
        string responseBody = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

        localPluginContext.Trace($"JiraIntegrationCRMI status={(int)response.StatusCode} body={responseBody}");

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidPluginExecutionException(
                $"Jira issue creation failed ({(int)response.StatusCode}): {responseBody}");
        }
    }
}

        private void CreateSalesforceAccount(ILocalPluginContext localPluginContext, Entity target){
            var tokenForm = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("grant_type", "client_credentials"),
                new KeyValuePair<string, string>("client_id", SfClientId),
                new KeyValuePair<string, string>("client_secret", SfClientSecret)
            });
            localPluginContext.Trace("63 -PostOperation step reached for API call.");

            var tokenResponse = HttpClient.PostAsync(SfTokenUrl, tokenForm).GetAwaiter().GetResult();
            var tokenBody = tokenResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult();

            if (!tokenResponse.IsSuccessStatusCode)
            {
                throw new InvalidPluginExecutionException(
                    $"Salesforce token request failed ({(int)tokenResponse.StatusCode}): {tokenBody}");
            }

            var accessToken = ExtractJsonString(tokenBody, "access_token");
            var instanceUrl = ExtractJsonString(tokenBody, "instance_url");

            if (string.IsNullOrWhiteSpace(accessToken))
            {
                throw new InvalidPluginExecutionException("Salesforce access_token was empty.");
            }

            string caseTitle = target.Contains("title") && target["title"] != null
                ? target["title"].ToString()
                : $"Dataverse Case {target.Id}";

            string escapedName = EscapeJsonString($"Case - {caseTitle}");
            string accountJson = $"{{\"Name\":\"{escapedName}\"}}";

            string accountUrl = !string.IsNullOrWhiteSpace(instanceUrl)
                ? $"{instanceUrl.TrimEnd('/')}/services/data/v60.0/sobjects/Account/"
                : SfCreateAccountUrl;

            using (var request = new HttpRequestMessage(HttpMethod.Post, accountUrl))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                request.Content = new StringContent(accountJson, Encoding.UTF8, "application/json");

                var createResponse = HttpClient.SendAsync(request).GetAwaiter().GetResult();
                var createBody = createResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult();

                if (!createResponse.IsSuccessStatusCode)
                {
                    throw new InvalidPluginExecutionException(
                        $"Salesforce Account create failed ({(int)createResponse.StatusCode}): {createBody}");
                }

                localPluginContext.Trace($"Created Salesforce Account for Case {target.Id}: {createBody}");
            }
        }

        private static string ExtractJsonString(string json, string propertyName)
        {
            var match = Regex.Match(json ?? string.Empty, $"\"{Regex.Escape(propertyName)}\"\\s*:\\s*\"([^\"]+)\"");
            return match.Success ? match.Groups[1].Value : null;
        }

        private static string EscapeJsonString(string value)
        {
            return (value ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n");
        }
    }
}